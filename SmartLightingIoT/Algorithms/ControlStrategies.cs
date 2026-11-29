using SmartLightingIoT.Models;
 
namespace SmartLightingIoT.Algorithms;
 
public sealed record ControlInput(double TargetLux, double Lux, double PreviousLux, double CurrentBrightness, double Confidence);
public sealed record ControlResult(double BrightnessPercent, string Explanation, IReadOnlyList<string> Rules);
 
public interface IControlStrategy
{
    ControlMethod Method { get; }
    ControlResult Calculate(ControlInput input);
}
 
public sealed class ThresholdStrategy : IControlStrategy
{
    public ControlMethod Method => ControlMethod.Threshold;
 
    public ControlResult Calculate(ControlInput input)
    {
        // Гістерезис із різними межами вмикання та зниження яскравості.
        double error = input.TargetLux - input.Lux;
        double brightness = error > 40 ? 100 : error < -40 ? 0 : input.CurrentBrightness;
        return new(brightness, $"Порогове правило, відхилення {error:F1} лк", ["threshold-hysteresis"]);
    }
}
 
public sealed class ProportionalStrategy : IControlStrategy
{
    public ControlMethod Method => ControlMethod.Proportional;
 
    public ControlResult Calculate(ControlInput input)
    {
        // Проєктний коефіцієнт перетворює відхилення в люксах на зміну яскравості.
        const double kp = 0.10;
        double error = input.TargetLux - input.Lux;
        double delta = Math.Clamp(kp * error, -30, 30);
        return new(Math.Clamp(input.CurrentBrightness + delta, 0, 100),
            $"Пропорційне коригування Δu={delta:F1} %, Kp={kp}", ["proportional"]);
    }
}
 
public sealed class FuzzyMamdaniStrategy : IControlStrategy
{
    public ControlMethod Method => ControlMethod.FuzzyMamdani;
 
    // У регуляторі Мамдані входи нормалізовані: помилка, тенденція освітленості та довіра до даних.
    private static double Tri(double x, double a, double b, double c)
    {
        if (x <= a || x >= c) return 0;
        if (Math.Abs(x - b) < 1e-9) return 1;
        return x < b ? (x - a) / (b - a) : (c - x) / (c - b);
    }
 
    private static double Trap(double x, double a, double b, double c, double d)
    {
        if (x < a || x > d) return 0;
        if (x >= b && x <= c) return 1;
        return x < b ? (b == a ? 1 : (x - a) / (b - a)) : (d == c ? 1 : (d - x) / (d - c));
    }
 
    public ControlResult Calculate(ControlInput input)
    {
        double error = Math.Clamp((input.TargetLux - input.Lux) / 400.0, -1, 1);
        double trend = Math.Clamp((input.Lux - input.PreviousLux) / 200.0, -1, 1);
        double trust = Math.Clamp(input.Confidence, 0, 1);
 
        double surplus = Trap(error, -1, -1, -0.4, -0.1);
        double normal = Tri(error, -0.2, 0, 0.2);
        double deficit = Trap(error, 0.1, 0.4, 1, 1);
        double falling = Trap(trend, -1, -1, -0.4, -0.05);
        double steady = Tri(trend, -0.2, 0, 0.2);
        double rising = Trap(trend, 0.05, 0.4, 1, 1);
        double low = Trap(trust, 0, 0, 0.2, 0.5);
        double medium = Tri(trust, 0.25, 0.55, 0.85);
        double high = Trap(trust, 0.65, 0.9, 1, 1);
 
        // Правила: (ступінь активації, очікувана зміна яскравості, назва правила).
        var rules = new (double Activation, double Center, string Name)[]
        {
            (Math.Min(Math.Min(deficit, falling), high), 24, "Дефіцит + спад освітленості + висока довіра"),
            (Math.Min(Math.Min(deficit, steady), high), 18, "Дефіцит + стабільне світло + висока довіра"),
            (Math.Min(Math.Min(deficit, rising), high), 9, "Дефіцит + зростання світла + висока довіра"),
            (Math.Min(surplus, high), -23, "Надлишок освітленості + висока довіра"),
            (Math.Min(normal, high), 0, "Норма + висока довіра"),
            (Math.Min(deficit, medium), 8, "Дефіцит + середня довіра"),
            (Math.Min(surplus, medium), -8, "Надлишок + середня довіра"),
            (low, 0, "Низька довіра: утримувати яскравість")
        };
 
        // Виведення min/max і дефаззифікація методом центра ваги на [-30; +30].
        double weightedSum = 0;
        double membershipSum = 0;
        for (int i = -300; i <= 300; i++)
        {
            double output = i / 10.0;
            double aggregated = 0;
            foreach (var rule in rules)
            {
                double outputMembership = Math.Max(0, 1 - Math.Abs(output - rule.Center) / 12.0);
                aggregated = Math.Max(aggregated, Math.Min(rule.Activation, outputMembership));
            }
            weightedSum += output * aggregated;
            membershipSum += aggregated;
        }
        double delta = membershipSum < 1e-9 ? 0 : weightedSum / membershipSum;
        var active = rules.Where(r => r.Activation > 0.01)
            .Select(r => $"{r.Name} (μ={r.Activation:F2})").ToArray();
        double brightness = Math.Clamp(input.CurrentBrightness + delta, 0, 100);
        return new(brightness, $"Mamdani: e={error:F2}, trend={trend:F2}, довіра={trust:F2}, Δu={delta:F1} %", active);
    }
}
