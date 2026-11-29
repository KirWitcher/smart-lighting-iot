using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using SmartLightingIoT.Algorithms;
using SmartLightingIoT.Models;
using SmartLightingIoT.Persistence;
namespace SmartLightingIoT.Services;

// Подія, стан та рішення зберігаються атомарно; повтори мають лише діагностичний запис.
public sealed class LightingService(IDbContextFactory<LightingDb> factory,
    IEnumerable<IControlStrategy> strategies, ILuminaireAdapter adapter, TimeProvider clock) : ISensorAdapter
{
    private readonly object gate = new();
    private readonly Dictionary<ControlMethod, IControlStrategy> methods = strategies.ToDictionary(x => x.Method);
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    { Converters = { new JsonStringEnumConverter() } };
    private DateTimeOffset Now => clock.GetUtcNow();
    public List<LightingZone> GetZones()
    {
        lock (gate) { using var db = factory.CreateDbContext(); return db.Zones.AsNoTracking().OrderBy(z => z.Id).ToList(); }
    }
    public LightingZone? GetZone(string id) => GetZones().FirstOrDefault(z => z.Id == id);
    public List<Observation> Observations(string? zoneId = null, long? from = null, long? to = null, int limit = 200)
    {
        using var db = factory.CreateDbContext();
        return db.Observations.AsNoTracking().Where(x => (zoneId == null || x.ZoneId == zoneId)
            && (!from.HasValue || x.ReceivedAt >= from) && (!to.HasValue || x.ReceivedAt <= to))
            .OrderByDescending(x => x.ReceivedAt).Take(Math.Clamp(limit, 1, 100000)).AsEnumerable()
            .Select(x => JsonSerializer.Deserialize<Observation>(x.Payload, Json)!).ToList();
    }
    public List<ControlDecision> Decisions(string? zoneId = null, long? from = null, long? to = null, int limit = 200)
    {
        using var db = factory.CreateDbContext();
        return db.Decisions.AsNoTracking().Where(x => (zoneId == null || x.ZoneId == zoneId)
            && (!from.HasValue || x.Timestamp >= from) && (!to.HasValue || x.Timestamp <= to))
            .OrderByDescending(x => x.Timestamp).Take(Math.Clamp(limit, 1, 100000)).AsEnumerable()
            .Select(x => JsonSerializer.Deserialize<ControlDecision>(x.Payload, Json)!).ToList();
    }
    public (Observation? Observation, ControlDecision? Decision, string? Error) Receive(SensorMessage m)
    {
        lock (gate)
        {
            using var db = factory.CreateDbContext();
            var z = db.Zones.Find(m.ZoneId ?? "");
            if (z == null) return (null, null, "Невідома зона");
            if (string.IsNullOrWhiteSpace(m.SensorId) || string.IsNullOrWhiteSpace(m.EventId))
            {
                db.Audit.Add(new() { Action = "invalid: відсутній sensorId/eventId" }); db.SaveChanges();
                return (null, null, "Відсутній sensorId або eventId");
            }
            if (db.Observations.Any(o => o.SensorId == m.SensorId && o.EventId == m.EventId))
            {
                db.Audit.Add(new() { Action = $"duplicate: {m.SensorId}/{m.EventId}" }); db.SaveChanges();
                return (new(m, Now, QualityStatus.Duplicate, "Повтор: стан та історію не змінено"), null, null);
            }
            var sensor = db.Devices.Find(m.SensorId);
            var last = m.MeasurementType == MeasurementType.Illuminance ? z.LastLuxAt : z.LastOccupancyAt;
            var quality = QualityStatus.Valid;
            var reason = "Перевірки пройдено";
            if (sensor == null || sensor.ZoneId != z.Id || sensor.Type != m.MeasurementType.ToString()
                || !Enum.IsDefined(m.MeasurementType) || !double.IsFinite(m.Value)
                || !double.IsFinite(m.Confidence) || m.Confidence is < 0 or > 1
                || m.Origin is not ("simulated" or "physical") || m.Timestamp > Now.AddSeconds(5)
                || (m.MeasurementType == MeasurementType.Illuminance && m.Value is < 0 or > 200000)
                || (m.MeasurementType == MeasurementType.Occupancy && m.Value is not (0 or 1)))
                (quality, reason) = (QualityStatus.Invalid, "Невідомий сенсор, тип, значення, походження або час");
            else if (Now - m.Timestamp > TimeSpan.FromSeconds(30) || last > m.Timestamp)
                (quality, reason) = (QualityStatus.Stale, "Застаріла або позачергова подія");
            var obs = new Observation(m, Now, quality, reason);
            var row = new ObservationRow { EventId = m.EventId, SensorId = m.SensorId, ZoneId = z.Id,
                ReceivedAt = Now.ToUnixTimeMilliseconds(), Payload = JsonSerializer.Serialize(obs, Json) };
            db.Observations.Add(row);
            ControlDecision? decision = null;
            if (quality == QualityStatus.Valid)
            {
                if (m.MeasurementType == MeasurementType.Illuminance)
                {
                    z.PreviousLux = z.LastLuxAt == null ? m.Value : z.MeasuredLux;
                    z.MeasuredLux = m.Value; z.LastLuxAt = m.Timestamp; z.Confidence = m.Confidence;
                }
                else
                {
                    z.LastOccupancyAt = m.Timestamp;
                    if (m.Value == 1) { z.Occupied = true; z.VacancySince = null; }
                    else { z.VacancySince ??= m.Timestamp; if (z.Occupied != true) z.Occupied = false; }
                }
                decision = Control(db, z, row.Id);
            }
            db.SaveChanges();
            return (obs, decision, null);
        }
    }
    private ControlDecision Control(LightingDb db, LightingZone z, Guid? observationId = null)
    {
        bool fresh = z.LastLuxAt != null && Now - z.LastLuxAt <= TimeSpan.FromSeconds(30)
            && z.LastOccupancyAt != null && Now - z.LastOccupancyAt <= TimeSpan.FromMinutes(5) && z.Confidence >= .25;
        if (z.LastOccupancyAt == null || Now - z.LastOccupancyAt > TimeSpan.FromMinutes(5)) z.Occupied = null;
        if (z.Occupied != null && z.VacancySince != null && Now - z.VacancySince >= TimeSpan.FromSeconds(z.VacancyDelaySeconds)) z.Occupied = false;
        if (z.ManualUntil > Now)
        {
            z.State = fresh ? "manual" : "manual / degraded";
            return Record(db, z, z.ManualBrightness, "Ручне перевизначення користувачем", ["manual"], observationId);
        }
        z.ManualUntil = null;
        if (!fresh)
        {
            z.State = "degraded";
            return Record(db, z, z.ConfirmedBrightnessPercent, "Недостатньо актуальних достовірних даних; утримання ACK", [], observationId, false);
        }
        z.State = "automatic";
        if (z.Occupied == false) return Record(db, z, 0, "Зона порожня; затримку вимкнення завершено", ["occupancy"], observationId);
        var r = methods[z.Method].Calculate(new(z.TargetLux, z.MeasuredLux, z.PreviousLux, z.ConfirmedBrightnessPercent, z.Confidence));
        return Record(db, z, r.BrightnessPercent, r.Explanation, r.Rules, observationId);
    }
    private ControlDecision Record(LightingDb db, LightingZone z, double value, string reason,
        IReadOnlyList<string> rules, Guid? source, bool send = true)
    {
        var changed = Math.Abs(value - z.ConfirmedBrightnessPercent) >= 1;
        AdapterResult result = !send ? new("degraded", null) : !changed
            ? new("unchanged", z.ConfirmedBrightnessPercent) : adapter.Send(z.AdapterMode, value);
        if (send) z.BrightnessPercent = value;
        if (result.Status == "simulated-ack") z.ConfirmedBrightnessPercent = result.Brightness!.Value;
        var d = new ControlDecision(Guid.NewGuid(), z.Id, Now, z.Method, value, result.Brightness,
            reason, result.Status, rules, z.MeasuredLux, z.TargetLux, z.Confidence, "1.0.0", source);
        db.Decisions.Add(new() { Id = d.Id, ZoneId = z.Id, Timestamp = Now.ToUnixTimeMilliseconds(), Payload = JsonSerializer.Serialize(d, Json) });
        return d;
    }
    public ControlDecision? Manual(string id, ManualControlRequest req)
    {
        if (!double.IsFinite(req.BrightnessPercent) || req.BrightnessPercent is < 0 or > 100 || req.DurationMinutes is < 1 or > 1440)
            throw new ArgumentException("Некоректні параметри ручного режиму");
        lock (gate)
        {
            using var db = factory.CreateDbContext(); var z = db.Zones.Find(id); if (z == null) return null;
            z.ManualUntil = Now.AddMinutes(req.DurationMinutes); z.ManualBrightness = req.BrightnessPercent;
            var d = Control(db, z); db.SaveChanges(); return d;
        }
    }
    public bool Configure(string id, Action<LightingZone> edit)
    {
        lock (gate)
        {
            using var db = factory.CreateDbContext(); var z = db.Zones.Find(id); if (z == null) return false;
            edit(z);
            if (!Enum.IsDefined(z.Method) || !double.IsFinite(z.TargetLux) || z.TargetLux is < 1 or > 2000
                || z.VacancyDelaySeconds is < 0 or > 3600 || z.AdapterMode is not ("ack" or "reject" or "timeout"))
                throw new ArgumentException("Некоректна конфігурація");
            db.SaveChanges(); return true;
        }
    }
    // Таймер запускає лише переходи режимів, а не повторне регулювання за тими самими даними.
    public void Tick()
    {
        lock (gate)
        {
            using var db = factory.CreateDbContext();
            foreach (var z in db.Zones)
            {
                if (z.LastOccupancyAt == null || Now - z.LastOccupancyAt > TimeSpan.FromMinutes(5)) z.Occupied = null;
                if (z.ManualUntil > Now && (z.LastLuxAt == null || Now - z.LastLuxAt > TimeSpan.FromSeconds(30)
                    || z.Occupied == null || z.Confidence < .25)) z.State = "manual / degraded";
                bool expired = z.ManualUntil != null && z.ManualUntil <= Now;
                bool vacancy = z.Occupied == true && z.VacancySince != null && Now - z.VacancySince >= TimeSpan.FromSeconds(z.VacancyDelaySeconds);
                bool stale = z.State == "automatic" && (z.LastLuxAt == null || Now - z.LastLuxAt > TimeSpan.FromSeconds(30)
                    || z.LastOccupancyAt == null || Now - z.LastOccupancyAt > TimeSpan.FromMinutes(5));
                if (expired || vacancy || stale) Control(db, z);
            }
            db.SaveChanges();
        }
    }
    public void CreateZone(string id, string name)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(id, "^[a-zA-Z0-9_-]{1,40}$") || string.IsNullOrWhiteSpace(name) || name.Length > 80)
            throw new ArgumentException("Некоректна назва або ідентифікатор");
        lock (gate)
        {
            using var db = factory.CreateDbContext();
            if (db.Zones.Any(x => x.Id == id)) throw new ArgumentException("Зона вже існує");
            db.Zones.Add(new() { Id = id, Name = name });
            foreach (var type in new[] { "Illuminance", "Occupancy", "Luminaire" })
                db.Devices.Add(new() { Id = $"{id}_{type}", ZoneId = id, Type = type });
            db.SaveChanges();
        }
    }
}
public sealed class ControlTicker(LightingService lighting, ILogger<ControlTicker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try { while (await timer.WaitForNextTickAsync(stoppingToken)) { try { lighting.Tick(); } catch (Exception e) { logger.LogError(e, "Control tick failed"); } } }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
