using System.Security.Claims;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using SmartLightingIoT.Algorithms;
using SmartLightingIoT.Models;
using SmartLightingIoT.Services;
using SmartLightingIoT.Persistence;
using SmartLightingIoT.Experiments;
using SmartLightingIoT.Components;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders(); builder.Logging.AddConsole();
var data = Path.GetFullPath(builder.Configuration["DataDirectory"] ?? Path.Combine(AppContext.BaseDirectory, "data"));
Directory.CreateDirectory(data);
builder.Services.AddDataProtection().SetApplicationName("SmartLightingIoT")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(data, "keys")));
builder.Services.AddDbContextFactory<LightingDb>(o => o.UseSqlite($"Data Source={Path.Combine(data, "lighting.db")}"));
builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
builder.Services.AddSingleton<IControlStrategy, ThresholdStrategy>();
builder.Services.AddSingleton<IControlStrategy, ProportionalStrategy>();
builder.Services.AddSingleton<IControlStrategy, FuzzyMamdaniStrategy>();
builder.Services.AddSingleton<ILuminaireAdapter, SimulatedLuminaireAdapter>();
builder.Services.AddSingleton<LightingService>();
builder.Services.AddSingleton<ISensorAdapter>(sp => sp.GetRequiredService<LightingService>());
builder.Services.AddSingleton<ExperimentRunner>();
builder.Services.AddSingleton<ExperimentSuite>();
builder.Services.AddHostedService<ControlTicker>();
builder.Services.AddRazorComponents();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
{
    o.Cookie.Name = "SmartLighting.Session"; o.Cookie.HttpOnly = true; o.Cookie.SameSite = SameSiteMode.Strict;
    o.ExpireTimeSpan = TimeSpan.FromHours(4);
    o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
    o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
});
builder.Services.AddAuthorization(o => o.AddPolicy("Admin", p => p.RequireRole("Admin")));
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false)));
var app = builder.Build();
var factory = app.Services.GetRequiredService<IDbContextFactory<LightingDb>>();
using (var db = factory.CreateDbContext())
{
    db.Database.EnsureCreated(); db.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");
    if (!db.Accounts.Any())
    {
        var credentials = new StringBuilder("Локальні облікові записи SmartLightingIoT\n");
        foreach (var (name, role) in new[] { ("admin", "Admin"), ("user", "User") })
        {
            var password = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(10));
            var a = new Account { Id = name, Role = role };
            a.PasswordHash = new PasswordHasher<Account>().HashPassword(a, password); db.Accounts.Add(a);
            credentials.AppendLine($"{name}: {password}");
        }
        db.SaveChanges(); File.WriteAllText(Path.Combine(data, "FIRST-RUN-ACCOUNTS.txt"), credentials.ToString());
    }
}
var lighting = app.Services.GetRequiredService<LightingService>();
if (!lighting.GetZones().Any()) for (int i = 1; i <= 3; i++) lighting.CreateZone($"zone_{i:00}", new[] { "Робоча зона", "Переговорна", "Зона відпочинку" }[i - 1]);
app.Use(async (context, next) =>
{
    // Custom-header не дозволяє сторонній HTML-формі виконувати мутації з cookie.
    if (context.Request.Path.StartsWithSegments("/api") && context.Request.Method is "POST" or "PUT" or "DELETE")
        if (context.Request.Headers["X-SmartLighting"] != "1") { context.Response.StatusCode = 400; return; }
    try { await next(); }
    catch (ArgumentException e) { context.Response.StatusCode = 400; await context.Response.WriteAsJsonAsync(new { error = e.Message }); }
});
app.UseStaticFiles(); app.UseAuthentication();
// Аудит охоплює також відмови, які зупиняються в middleware авторизації.
app.Use(async (ctx, next) =>
{
    await next();
    if (ctx.Response.StatusCode is 401 or 403)
    {
        using var db = factory.CreateDbContext();
        db.Audit.Add(new() { Actor = ctx.User.Identity?.Name ?? "anonymous", Action = $"{ctx.Response.StatusCode} {ctx.Request.Method} {ctx.Request.Path}" });
        await db.SaveChangesAsync();
    }
});
app.UseAuthorization(); app.UseAntiforgery();
app.MapPost("/api/login", async (LoginRequest request, HttpContext context) =>
{
    using var db = factory.CreateDbContext();
    var a = string.IsNullOrWhiteSpace(request.Username) ? null : db.Accounts.Find(request.Username);
    if (a == null || string.IsNullOrEmpty(request.Password) || new PasswordHasher<Account>().VerifyHashedPassword(a, a.PasswordHash, request.Password) == PasswordVerificationResult.Failed)
    {
        db.Audit.Add(new() { Actor = request.Username ?? "", Action = "login-failed" }); db.SaveChanges(); return Results.Unauthorized();
    }
    await context.SignInAsync(new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, a.Id), new Claim(ClaimTypes.Role, a.Role) }, "Cookies")));
    return Results.Ok(new { username = a.Id, role = a.Role });
});
app.MapPost("/api/logout", async (HttpContext c) => { await c.SignOutAsync(); return Results.NoContent(); }).RequireAuthorization();
app.MapGet("/api/me", (HttpContext c) => Results.Ok(new { username = c.User.Identity!.Name, role = c.User.FindFirstValue(ClaimTypes.Role) })).RequireAuthorization();
var api = app.MapGroup("/api").RequireAuthorization();
api.MapGet("/zones", () => lighting.GetZones());
api.MapGet("/zones/{id}", (string id) => lighting.GetZone(id) is { } z ? Results.Ok(z) : Results.NotFound());
api.MapGet("/devices", () => { using var db = factory.CreateDbContext(); return db.Devices.AsNoTracking().ToList(); });
api.MapGet("/observations", (string? zoneId, long? from, long? to) => lighting.Observations(zoneId, from, to));
api.MapGet("/decisions", (string? zoneId, long? from, long? to) => lighting.Decisions(zoneId, from, to));
api.MapPost("/observations", (SensorMessage message) =>
{
    var r = lighting.Receive(message);
    return r.Error == null ? Results.Ok(new { r.Observation, r.Decision }) : Results.BadRequest(new { error = r.Error });
}).RequireAuthorization("Admin");
api.MapPost("/zones", (CreateZoneRequest r) => { lighting.CreateZone(r.Id, r.Name); return Results.Created($"/api/zones/{r.Id}", lighting.GetZone(r.Id)); }).RequireAuthorization("Admin");
api.MapPut("/zones/{id}/config", (string id, ZoneConfig r) => lighting.Configure(id, z => { z.TargetLux = r.TargetLux; z.Method = r.Method; z.VacancyDelaySeconds = r.VacancyDelaySeconds; z.AdapterMode = r.AdapterMode; }) ? Results.NoContent() : Results.NotFound()).RequireAuthorization("Admin");
api.MapPost("/zones/{id}/manual", (string id, ManualControlRequest r) => lighting.Manual(id, r) is { } d ? Results.Ok(d) : Results.NotFound());
api.MapPost("/zones/{id}/automatic", (string id) => { bool ok = lighting.Configure(id, z => z.ManualUntil = DateTimeOffset.MinValue); lighting.Tick(); return ok ? Results.NoContent() : Results.NotFound(); });
api.MapPost("/zones/{id}/compare", (string id, SimulationRequest r, IEnumerable<IControlStrategy> strategies) =>
{
    var z = lighting.GetZone(id); if (z == null) return Results.NotFound();
    if (!double.IsFinite(r.Lux + r.Confidence) || r.Lux is < 0 or > 200000 || r.Confidence is < 0 or > 1) return Results.BadRequest();
    return Results.Ok(strategies.Select(s => new { method = s.Method.ToString(), result = !r.Occupied ? new ControlResult(0, "Порожня зона", []) : r.Confidence < .25 ? new(z.ConfirmedBrightnessPercent, "degraded", []) : s.Calculate(new(z.TargetLux, r.Lux, z.PreviousLux, z.ConfirmedBrightnessPercent, r.Confidence)) }));
}).RequireAuthorization("Admin");
api.MapPost("/experiments", (ExperimentSuite suite) => { var report = suite.Run(); var row = suite.Save(report); return Results.Ok(new { row.Id, row.Timestamp, report }); }).RequireAuthorization("Admin");
api.MapGet("/experiments", () => { using var db = factory.CreateDbContext(); return db.Experiments.AsNoTracking().Select(x => new { x.Id, x.Timestamp }).ToList(); }).RequireAuthorization("Admin");
api.MapGet("/experiments/{id:guid}", (Guid id) => { using var db = factory.CreateDbContext(); return db.Experiments.Find(id) is { } r ? Results.Text(r.Payload, "application/json") : Results.NotFound(); }).RequireAuthorization("Admin");
api.MapGet("/audit", () => { using var db = factory.CreateDbContext(); return db.Audit.AsNoTracking().OrderByDescending(x => x.Id).Take(200).ToList(); }).RequireAuthorization("Admin");
api.MapGet("/export/observations.csv", (string? zoneId, long? from, long? to) =>
{
    var rows = lighting.Observations(zoneId, from, to, 100000);
    var sb = new StringBuilder("event_id,zone_id,sensor_id,type,value,timestamp_utc,received_utc,quality,origin\r\n");
    foreach (var r in rows) sb.AppendLine(string.Join(",", new[] { r.Message.EventId, r.Message.ZoneId, r.Message.SensorId, r.Message.MeasurementType.ToString(), r.Message.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), r.Message.Timestamp.ToUniversalTime().ToString("O"), r.ReceivedAt.ToUniversalTime().ToString("O"), r.Quality.ToString(), r.Message.Origin }.Select(Csv)));
    return Results.File(Encoding.UTF8.GetBytes("\uFEFF" + sb), "text/csv; charset=utf-8", "observations.csv");
}).RequireAuthorization("Admin");
api.MapGet("/export/decisions.csv", (string? zoneId, long? from, long? to) =>
{
    var sb = new StringBuilder("id,zone_id,timestamp_utc,method,version,input_lux,target_lux,requested_percent,ack_percent,status,reason,origin\r\n");
    string N(double v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);
    foreach (var d in lighting.Decisions(zoneId, from, to, 100000))
        sb.AppendLine(string.Join(",", new[] { d.Id.ToString(), d.ZoneId, d.Timestamp.ToUniversalTime().ToString("O"), d.Method.ToString(), d.AlgorithmVersion, N(d.InputLux), N(d.TargetLux), N(d.RequestedBrightness), d.AcknowledgedBrightness.HasValue ? N(d.AcknowledgedBrightness.Value) : "", d.Status, d.Reason, "simulated-actuator" }.Select(Csv)));
    return Results.File(Encoding.UTF8.GetBytes("\uFEFF" + sb), "text/csv; charset=utf-8", "decisions.csv");
}).RequireAuthorization("Admin");
app.MapRazorComponents<App>();
app.MapGet("/health", () => new { product = "SmartLightingIoT", version = "1.0.0" });
app.Run();
static string Csv(string s) => "\"" + ((s.StartsWith('=') || s.StartsWith('+') || s.StartsWith('-') || s.StartsWith('@')) ? "'" : "") + s.Replace("\"", "\"\"") + "\"";
public sealed record LoginRequest(string Username, string Password);
public sealed record CreateZoneRequest(string Id, string Name);
public sealed record ZoneConfig(double TargetLux, ControlMethod Method, int VacancyDelaySeconds, string AdapterMode);
