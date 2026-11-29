namespace SmartLightingIoT.Models;
 
// Типи сенсорних повідомлень і стратегії керування.
public enum MeasurementType { Illuminance, Occupancy }
public enum QualityStatus { Valid, Stale, Invalid, Duplicate }
public enum ControlMethod { Threshold, Proportional, FuzzyMamdani }
 
public sealed record SensorMessage(
    string EventId,
    string ZoneId,
    string SensorId,
    MeasurementType MeasurementType,
    double Value,
    DateTimeOffset Timestamp,
    double Confidence = 1,
    string Origin = "simulated");
 
public sealed record Observation(
    SensorMessage Message,
    DateTimeOffset ReceivedAt,
    QualityStatus Quality,
    string Reason);
 
public sealed class LightingZone
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public double TargetLux { get; set; } = 400;
    public double MeasuredLux { get; set; } = 0;
    public bool? Occupied { get; set; }
    public double BrightnessPercent { get; set; }
    public double ConfirmedBrightnessPercent { get; set; }
    public double Confidence { get; set; } = 1;
    public ControlMethod Method { get; set; } = ControlMethod.FuzzyMamdani;
    public DateTimeOffset? LastLuxAt { get; set; }
    public DateTimeOffset? LastOccupancyAt { get; set; }
    public double PreviousLux { get; set; }
    public DateTimeOffset? ManualUntil { get; set; }
    public double ManualBrightness { get; set; }
    public int VacancyDelaySeconds { get; set; } = 20;
    public DateTimeOffset? VacancySince { get; set; }
    public string AdapterMode { get; set; } = "ack";
    public string State { get; set; } = "degraded";
}
 
public sealed record ControlDecision(
    Guid Id,
    string ZoneId,
    DateTimeOffset Timestamp,
    ControlMethod Method,
    double RequestedBrightness,
    double? AcknowledgedBrightness,
    string Reason,
    string Status,
    IReadOnlyList<string> ActivatedRules,
    double InputLux = 0, double TargetLux = 400, double Confidence = 1,
    string AlgorithmVersion = "1.0.0", Guid? ObservationId = null);
 
public sealed record ManualControlRequest(double BrightnessPercent, int DurationMinutes);
public sealed record MethodUpdateRequest(ControlMethod Method);
public sealed record ProfileUpdateRequest(double TargetLux);
public sealed record SimulationRequest(double Lux, bool Occupied, double Confidence = 1);
