using SmartLightingIoT.Persistence;
using SmartLightingIoT.Services;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
namespace SmartLightingIoT.Experiments;
public sealed record Trial(string Scenario, int Seed, ExperimentReport Report);
public sealed record SuiteReport(string Version, string Origin, string Dataset, IReadOnlyList<Trial> Trials);
public sealed class ExperimentSuite(ExperimentRunner runner, IDbContextFactory<LightingDb> factory)
{
    public SuiteReport Run()
    {
        var trials = new List<Trial>();
        foreach (string scenario in new[] { "S1", "S2", "S3", "S4" })
        foreach (int seed in Enumerable.Range(1, 5))
            trials.Add(new(scenario, seed, runner.Run(Create(scenario, seed), new())));
        return new("1.0.0", "simulated", "S1-S4-v1; 3600 s; dt=5 s; seeds=1..5; noise=uniform[-12,12] lux", trials);
    }
    public ExperimentRow Save(SuiteReport report)
    {
        using var db = factory.CreateDbContext();
        var row = new ExperimentRow { Payload = JsonSerializer.Serialize(report, LightingService.Json) };
        db.Experiments.Add(row); db.SaveChanges(); return row;
    }
    public static IReadOnlyList<ScenarioPoint> Create(string scenario, int seed)
    {
        var r = new Random(seed); var points = new List<ScenarioPoint>();
        for (int t = 0; t <= 3600; t += 5)
        {
            double daylight = scenario switch { "S1" => 150 + 250.0 * t / 3600, "S2" => t < 1800 ? 320 : 150, "S3" => 380 + 20 * Math.Sin(t / 17.0), _ => 190 + 45 * Math.Sin(t / 400.0) };
            bool available = scenario != "S4" || t is < 1500 or >= 1650;
            double trust = scenario == "S4" && t is >= 2400 and < 2550 ? .1 : .95;
            points.Add(new(t, daylight, t >= 300 && t < 3300, trust, available, r.NextDouble() * 24 - 12));
        }
        return points;
    }
}
