using SmartLightingIoT.Algorithms;
 
namespace SmartLightingIoT.Experiments;
 
// Дослідницький стенд: моделювання не є фізичним вимірюванням.
public sealed class ExperimentRunner
{
    private readonly IReadOnlyList<IControlStrategy> _strategies;
 
    public ExperimentRunner(IEnumerable<IControlStrategy> strategies)
    {
        _strategies = strategies.ToArray();
    }
 
    public ExperimentReport Run(
        IReadOnlyList<ScenarioPoint> scenario,
        ExperimentSettings settings)
    {
        if (scenario.Count < 2)
            throw new ArgumentException("Необхідно щонайменше два відліки сценарію.");
        if (scenario[0].Second != 0 ||
            scenario.Zip(scenario.Skip(1), (a, b) => b.Second > a.Second).Any(ok => !ok))
            throw new ArgumentException("Час сценарію має зростати від нуля.");
        if (settings.TargetLux <= 0 || settings.LuxPerBrightnessPercent <= 0 ||
            settings.NominalPowerW <= settings.StandbyPowerW || settings.StandbyPowerW < 0 ||
            settings.SignificantChangePercent <= 0 || settings.ComfortToleranceLux <= 0 || settings.ReactionEventSecond < 0 ||
            !double.IsFinite(settings.TargetLux + settings.LuxPerBrightnessPercent + settings.NominalPowerW + settings.StandbyPowerW) ||
            scenario.Any(p => !double.IsFinite(p.DaylightLux + p.Confidence + p.SensorNoiseLux) || p.DaylightLux < 0 || p.Confidence is < 0 or > 1))
            throw new ArgumentException("Некоректна конфігурація досліду.");
 
        var metrics = new List<ExperimentMetrics>();
        var traces = new Dictionary<string, IReadOnlyList<ExperimentSample>>();
 
        foreach (var strategy in _strategies)
        {
            // Для кожного методу створюється незалежний стан із нульовою яскравістю.
            double brightness = 0;
            double previousLux = scenario[0].DaylightLux;
            double energyWh = 0;
            double absoluteErrorSum = 0;
            double occupiedSeconds = 0;
            double belowTargetSeconds = 0;
            int changes = 0, commands = 0, degraded = 0;
            double? reactionSeconds = null;
            var rows = new List<ExperimentSample>();
 
            for (int i = 0; i < scenario.Count; i++)
            {
                var step = scenario[i];
                if (i == scenario.Count - 1) break; // Термінальна точка не створює команду.
                int dt = i + 1 < scenario.Count
                    ? scenario[i + 1].Second - step.Second
                    : 0;
                // Припускається лінійна залежність світлового внеску від рівня команди.
                double lux = step.DaylightLux +
                             brightness * settings.LuxPerBrightnessPercent + step.SensorNoiseLux;
                string status;
                double next = brightness;
 
                if (!step.SensorAvailable || step.Confidence < 0.25)
                {
                    // Без актуального спостереження регулятор не видає нову команду.
                    degraded++;
                    status = "degraded";
                }
                else if (!step.Occupied)
                {
                    next = 0;
                    status = "unoccupied";
                }
                else
                {
                    var input = new ControlInput(
                        settings.TargetLux, lux, previousLux,
                        brightness, step.Confidence);
                    next = strategy.Calculate(input).BrightnessPercent;
                    status = "modelled";
                }
 
                next = Math.Clamp(next, 0, 100);
                if (Math.Abs(next - brightness) >= settings.SignificantChangePercent)
                    changes++;
                if (Math.Abs(next - brightness) >= 1)
                    commands++;
                brightness = next;
 
                // Метрики оцінюють новий стан світильника після керувальної дії.
                double resultingLux = step.DaylightLux +
                                      brightness * settings.LuxPerBrightnessPercent;
                double power = settings.StandbyPowerW +
                    (settings.NominalPowerW - settings.StandbyPowerW) *
                    brightness / 100.0;
                if (reactionSeconds == null && step.Second >= settings.ReactionEventSecond && step.Occupied &&
                    Math.Abs(resultingLux - settings.TargetLux) <= settings.ComfortToleranceLux)
                    reactionSeconds = step.Second - settings.ReactionEventSecond;
                energyWh += power * dt / 3600.0;
 
                if (step.Occupied && dt > 0)
                {
                    occupiedSeconds += dt;
                    absoluteErrorSum += Math.Abs(settings.TargetLux - resultingLux) * dt;
                    if (resultingLux < settings.TargetLux)
                        belowTargetSeconds += dt;
                }
 
                rows.Add(new ExperimentSample(step.Second, step.DaylightLux,
                    resultingLux, step.Occupied, brightness, power, status));
                previousLux = lux;
            }
 
            string name = strategy.Method.ToString();
            metrics.Add(new ExperimentMetrics(
                name, energyWh,
                occupiedSeconds > 0 ? absoluteErrorSum / occupiedSeconds : 0,
                changes,
                occupiedSeconds > 0 ? 100 * belowTargetSeconds / occupiedSeconds : 0,
                commands, degraded, reactionSeconds));
            traces[name] = rows;
        }
 
        return new ExperimentReport(settings, metrics, traces);
    }
}
