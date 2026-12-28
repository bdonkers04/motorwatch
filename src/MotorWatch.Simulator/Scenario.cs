namespace MotorWatch.Simulator;

/// <summary>A repeating four-minute script, so every kind of fault shows up without any input.</summary>
public static class Scenario
{
    public static readonly TimeSpan Length = TimeSpan.FromMinutes(4);

    private static readonly (string MotorId, Condition Condition, int From, int To)[] Events =
    [
        ("conveyor-1", Condition.Overload, 20, 50),
        ("pump-1", Condition.PhaseLoss, 60, 75),
        ("compressor-1", Condition.PhaseImbalance, 90, 125),
        ("fan-1", Condition.BlockedCooling, 150, 215),
        ("conveyor-1", Condition.Offline, 200, 230),
    ];

    public static Condition At(string motorId, TimeSpan elapsed)
    {
        var second = elapsed.TotalSeconds % Length.TotalSeconds;
        return Events
            .Where(e => e.MotorId == motorId && second >= e.From && second < e.To)
            .Select(e => e.Condition)
            .FirstOrDefault(Condition.Normal);
    }
}
