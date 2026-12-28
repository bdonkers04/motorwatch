namespace MotorWatch.Service;

/// <summary>Decides which faults a motor's most recent readings show. It has no state and touches no database.</summary>
public static class FaultDetector
{
    /// <summary>A fault has to show in this many readings in a row, so one odd sample can't raise an alert.</summary>
    public const int WindowSize = 5;

    /// <summary>Below this share of rated current, a motor is treated as stopped.</summary>
    private const decimal RunningLoad = 0.10m;

    /// <summary>A phase below this share of the highest phase is treated as lost.</summary>
    private const decimal LostPhase = 0.10m;

    /// <summary>The largest difference from the average that is still acceptable.</summary>
    private const decimal MaxImbalance = 0.10m;

    public static bool IsRunning(Motor motor, Reading reading) =>
        reading.HighestAmps >= motor.RatedAmps * RunningLoad;

    /// <summary>
    /// Compares the latest readings to the motor's limits. A fault starts when every reading in the window
    /// shows it, and clears when none do. In between it is unchanged, so an alert can't flicker on and off.
    /// </summary>
    public static IEnumerable<FaultChange> Evaluate(Motor motor, IReadOnlyCollection<Reading> latest)
    {
        if (latest.Count < WindowSize)
        {
            yield break;
        }

        foreach (var (kind, isFaulty, describe) in Rules)
        {
            var faulty = latest.Count(reading => isFaulty(motor, reading));
            if (faulty == latest.Count)
            {
                yield return new FaultChange(kind, IsActive: true, describe(motor, latest.MaxBy(r => r.RecordedAt)!));
            }
            else if (faulty == 0)
            {
                yield return new FaultChange(kind, IsActive: false, Message: "");
            }
        }
    }

    private static readonly (FaultKind Kind, Func<Motor, Reading, bool> IsFaulty, Func<Motor, Reading, string> Describe)[]
        Rules =
        [
            (FaultKind.Overload,
                (motor, r) => r.HighestAmps > motor.RatedAmps * motor.ServiceFactor,
                (motor, r) => $"Drawing {r.HighestAmps:0.0} A. The limit is {motor.RatedAmps * motor.ServiceFactor:0.0} A."),

            (FaultKind.PhaseLoss,
                HasLostPhase,
                (_, r) => $"Phase {LowestPhase(r)} dropped to {r.LowestAmps:0.0} A while the motor is running."),

            // A lost phase is also badly unbalanced, so report only the more serious fault.
            (FaultKind.PhaseImbalance,
                (motor, r) => IsRunning(motor, r) && !HasLostPhase(motor, r) && Imbalance(r) > MaxImbalance,
                (_, r) => $"Phase currents are {Imbalance(r):P0} out of balance."),

            (FaultKind.HighTemperature,
                (motor, r) => r.TemperatureC > motor.MaxTemperatureC,
                (motor, r) => $"Windings are at {r.TemperatureC:0} °C. The limit is {motor.MaxTemperatureC:0} °C."),
        ];

    private static bool HasLostPhase(Motor motor, Reading reading) =>
        IsRunning(motor, reading) && reading.LowestAmps < reading.HighestAmps * LostPhase;

    /// <summary>The largest difference from the average current, as a share of the average.</summary>
    private static decimal Imbalance(Reading reading)
    {
        var average = reading.AverageAmps;
        return Math.Max(reading.HighestAmps - average, average - reading.LowestAmps) / average;
    }

    private static char LowestPhase(Reading reading) =>
        reading.LowestAmps == reading.AmpsA ? 'A' : reading.LowestAmps == reading.AmpsB ? 'B' : 'C';
}

public record FaultChange(FaultKind Kind, bool IsActive, string Message);
