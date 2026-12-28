namespace MotorWatch.Simulator;

public enum Condition
{
    Normal,
    Overload,
    PhaseLoss,
    PhaseImbalance,
    BlockedCooling,
    Offline,
}

public record Sample(DateTimeOffset RecordedAt, double AmpsA, double AmpsB, double AmpsC, double TemperatureC);

/// <summary>A motor that behaves roughly like a real one: more current makes it hotter, but not right away.</summary>
public sealed class SimulatedMotor(string id, double ratedAmps, double load, Random random)
{
    private const double Ambient = 22;

    /// <summary>How far above ambient the windings settle at full load.</summary>
    private const double FullLoadRise = 70;

    /// <summary>The share of the remaining temperature gap that closes each second.</summary>
    private const double WarmingRate = 0.03;

    private double _temperature = Ambient + FullLoadRise * load * load;

    public string Id => id;

    /// <summary>Moves the motor forward one second. Returns null while it is offline.</summary>
    public Sample? Next(Condition condition, DateTimeOffset now)
    {
        var amps = ratedAmps * load;
        var (a, b, c) = condition switch
        {
            Condition.Overload => (amps * 1.6, amps * 1.6, amps * 1.6),
            // With one phase gone, the other two carry about 1.73 times the current to do the same work.
            Condition.PhaseLoss => (amps * Math.Sqrt(3), 0, amps * Math.Sqrt(3)),
            Condition.PhaseImbalance => (amps * 1.15, amps, amps * 0.80),
            _ => (amps, amps, amps),
        };

        var heat = (a * a + b * b + c * c) / (3 * ratedAmps * ratedAmps);
        var target = Ambient + FullLoadRise * heat + (condition == Condition.BlockedCooling ? 110 : 0);
        _temperature += (target - _temperature) * WarmingRate;

        return condition == Condition.Offline
            ? null
            : new Sample(now, Noisy(a), Noisy(b), Noisy(c), Math.Round(_temperature + random.NextDouble() - 0.5, 1));
    }

    private double Noisy(double amps) => Math.Round(amps * (0.985 + 0.03 * random.NextDouble()), 2);
}
