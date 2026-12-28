using MotorWatch.Service;
using MotorWatch.Simulator;

namespace MotorWatch.Tests;

/// <summary>Checks that each simulated problem really sets off the matching alert.</summary>
public class SimulatorTests
{
    [Theory]
    [InlineData(Condition.Normal, new FaultKind[0])]
    [InlineData(Condition.Overload, new[] { FaultKind.Overload })]
    [InlineData(Condition.PhaseLoss, new[] { FaultKind.Overload, FaultKind.PhaseLoss })]
    [InlineData(Condition.PhaseImbalance, new[] { FaultKind.PhaseImbalance })]
    [InlineData(Condition.BlockedCooling, new[] { FaultKind.HighTemperature })]
    public void Each_condition_causes_the_matching_fault(Condition condition, FaultKind[] expected)
    {
        var motor = new Motor("m", "Motor", "Shop", 10, 1.15m, 130);
        var simulated = new SimulatedMotor("m", ratedAmps: 10, load: 0.8, new Random(1));

        // Run every second in order. The motor needs time to heat up before the last few readings.
        var samples = new List<Sample>();
        for (var second = 0; second < 55; second++)
        {
            samples.Add(simulated.Next(condition, DateTimeOffset.UnixEpoch.AddSeconds(second))!);
        }
        var readings = samples
            .Select(s => new Reading(
                s.RecordedAt.UtcDateTime, (decimal)s.AmpsA, (decimal)s.AmpsB, (decimal)s.AmpsC, (decimal)s.TemperatureC))
            .TakeLast(FaultDetector.WindowSize)
            .ToList();

        var active = FaultDetector.Evaluate(motor, readings).Where(change => change.IsActive).Select(c => c.Kind);
        Assert.Equal(expected, active);
    }

    [Fact]
    public void An_offline_motor_sends_nothing() =>
        Assert.Null(new SimulatedMotor("m", 10, 0.8, new Random(1)).Next(Condition.Offline, DateTimeOffset.UnixEpoch));

    [Fact]
    public void The_scenario_repeats()
    {
        var overload = TimeSpan.FromSeconds(30);

        Assert.Equal(Condition.Overload, Scenario.At("conveyor-1", overload));
        Assert.Equal(Condition.Overload, Scenario.At("conveyor-1", overload + Scenario.Length));
        Assert.Equal(Condition.Normal, Scenario.At("pump-1", overload));
    }
}
