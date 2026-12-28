namespace MotorWatch.Service;

/// <summary>A motor and the limits from its nameplate.</summary>
public record Motor(
    string Id,
    string Name,
    string Location,
    decimal RatedAmps,
    decimal ServiceFactor,
    decimal MaxTemperatureC)
{
    /// <summary>The most current any phase should draw, rounded to what the dashboard shows.</summary>
    public decimal MaxAmps => Math.Round(RatedAmps * ServiceFactor, 1, MidpointRounding.AwayFromZero);
}

/// <summary>One sample from a motor: the current on each phase, and the winding temperature.</summary>
public record Reading(DateTime RecordedAt, decimal AmpsA, decimal AmpsB, decimal AmpsC, decimal TemperatureC)
{
    public decimal HighestAmps => Math.Max(AmpsA, Math.Max(AmpsB, AmpsC));
    public decimal LowestAmps => Math.Min(AmpsA, Math.Min(AmpsB, AmpsC));
    public decimal AverageAmps => (AmpsA + AmpsB + AmpsC) / 3;
}

public enum FaultKind
{
    Overload,
    PhaseLoss,
    PhaseImbalance,
    HighTemperature,
    Offline,
}

/// <summary>A fault that was detected. ClosedAt is null while it is still active.</summary>
public record Alert(int Id, string MotorId, FaultKind Kind, string Message, DateTime OpenedAt, DateTime? ClosedAt);

public record MotorStatus(
    Motor Motor,
    string State,
    Reading? Latest,
    IReadOnlyList<Reading> History,
    IReadOnlyList<Alert> ActiveAlerts);

public record Dashboard(DateTime GeneratedAt, IReadOnlyList<MotorStatus> Motors, IReadOnlyList<Alert> RecentAlerts);
