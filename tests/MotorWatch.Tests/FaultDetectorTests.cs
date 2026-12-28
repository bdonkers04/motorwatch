using MotorWatch.Service;

namespace MotorWatch.Tests;

public class FaultDetectorTests
{
    // Limits: 11.5 A (10 A x 1.15) and 130 °C
    private static readonly Motor Motor = new("m", "Motor", "Shop", 10, 1.15m, 130);

    [Fact]
    public void A_healthy_motor_has_no_faults() => Assert.Empty(Active(8, 8.2m, 7.9m));

    [Fact]
    public void A_stopped_motor_has_no_faults() => Assert.Empty(Active(0, 0, 0));

    [Fact]
    public void Running_up_to_the_service_factor_is_allowed() => Assert.Empty(Active(11.5m, 11.5m, 11.5m));

    [Fact]
    public void Running_past_the_service_factor_is_an_overload() =>
        Assert.Equal([FaultKind.Overload], Active(11.6m, 11.6m, 11.6m));

    [Fact]
    public void A_dead_phase_is_a_phase_loss_and_not_an_imbalance() =>
        Assert.Equal([FaultKind.PhaseLoss], Active(11, 0, 11));

    [Fact]
    public void A_loaded_motor_that_loses_a_phase_also_overloads() =>
        Assert.Equal([FaultKind.Overload, FaultKind.PhaseLoss], Active(13.9m, 0, 13.9m));

    [Theory]
    [InlineData(8.8, 8, 7.2, false)] // exactly 10% from the average
    [InlineData(9.2, 8, 6.4, true)]
    public void Uneven_phases_are_an_imbalance(double a, double b, double c, bool expected) =>
        Assert.Equal(expected, Active((decimal)a, (decimal)b, (decimal)c).Contains(FaultKind.PhaseImbalance));

    [Fact]
    public void Hot_windings_are_a_fault_even_when_the_motor_is_stopped() =>
        Assert.Equal([FaultKind.HighTemperature], Active(0, 0, 0, temperature: 131));

    [Fact]
    public void One_bad_reading_changes_nothing()
    {
        var readings = Readings(8, 8, 8);
        readings[2] = readings[2] with { AmpsA = 20, AmpsB = 20, AmpsC = 20 };

        Assert.DoesNotContain(FaultDetector.Evaluate(Motor, readings), change => change.Kind == FaultKind.Overload);
    }

    [Fact]
    public void A_fault_clears_once_every_reading_is_normal()
    {
        var change = FaultDetector.Evaluate(Motor, Readings(8, 8, 8)).Single(c => c.Kind == FaultKind.Overload);

        Assert.False(change.IsActive);
    }

    [Fact]
    public void Nothing_is_decided_until_there_are_enough_readings() =>
        Assert.Empty(FaultDetector.Evaluate(Motor, Readings(20, 20, 20)[1..]));

    private static FaultKind[] Active(decimal a, decimal b, decimal c, decimal temperature = 60) =>
        FaultDetector.Evaluate(Motor, Readings(a, b, c, temperature))
            .Where(change => change.IsActive)
            .Select(change => change.Kind)
            .ToArray();

    private static Reading[] Readings(decimal a, decimal b, decimal c, decimal temperature = 60) =>
        Enumerable.Range(0, FaultDetector.WindowSize)
            .Select(second => new Reading(DateTime.UnixEpoch.AddSeconds(second), a, b, c, temperature))
            .ToArray();
}
