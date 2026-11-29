namespace SmartLightingIoT.Experiments;
 
public static class DemoScenarioFactory
{
    // Детермінований синтетичний сценарій: однаковий для всіх регуляторів.
    // Ці дані демонструють методику, а не відтворюють реальне приміщення.
    public static IReadOnlyList<ScenarioPoint> Create()
    {
        var points = new List<ScenarioPoint>();
        for (int minute = 0; minute <= 60; minute++)
        {
            double daylight = 185 + 2.1 * minute +
                              42 * Math.Sin(minute / 7.0);
            if (minute >= 36 && minute < 46) daylight -= 115;
 
            bool occupied = minute >= 8 && minute <= 52;
            bool available = minute is not (29 or 30);
            double confidence = minute is >= 27 and <= 32 ? 0.55 : 0.95;
 
            points.Add(new ScenarioPoint(
                minute * 60,
                daylight,
                occupied,
                confidence,
                available));
        }
        return points;
    }
}
