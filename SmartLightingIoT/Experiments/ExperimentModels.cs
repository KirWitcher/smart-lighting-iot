using SmartLightingIoT.Models;
 
namespace SmartLightingIoT.Experiments;
 
// Один рядок контрольного сценарію містить стан довкілля, але не результат алгоритму.
public sealed record ScenarioPoint(
    int Second,
    double DaylightLux,
    bool Occupied,
    double Confidence,
    bool SensorAvailable = true, double SensorNoiseLux = 0);
 
// Параметри моделі повинні бути однаковими для всіх стратегій.
public sealed record ExperimentSettings(
    double TargetLux = 400,
    double LuxPerBrightnessPercent = 3.0,
    double NominalPowerW = 36,
    double StandbyPowerW = 1,
    int SignificantChangePercent = 5,
    int ReactionEventSecond = 1800,
    double ComfortToleranceLux = 20);
 
public sealed record ExperimentSample(
    int Second,
    double DaylightLux,
    double MeasuredLux,
    bool Occupied,
    double RequestedBrightness,
    double EstimatedPowerW,
    string Status);
 
public sealed record ExperimentMetrics(
    string Method,
    double EstimatedEnergyWh,
    double OccupiedMaeLux,
    int SignificantChanges,
    double OccupiedBelowTargetPercent,
    int Commands,
    int DegradedIntervals,
    double? ReactionSeconds);
 
public sealed record ExperimentReport(
    ExperimentSettings Settings,
    IReadOnlyList<ExperimentMetrics> Metrics,
    IReadOnlyDictionary<string, IReadOnlyList<ExperimentSample>> Traces);
