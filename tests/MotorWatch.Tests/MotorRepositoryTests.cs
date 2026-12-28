using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;
using MotorWatch.Service;
using MotorWatch.Service.Data;

namespace MotorWatch.Tests;

public sealed class MotorRepositoryTests : IAsyncLifetime
{
    private const string Pump = "pump-1";
    private static readonly DateTime Start = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private TestDatabase _database = null!;
    private MotorRepository _repository = null!;

    public async Task InitializeAsync()
    {
        if (Environment.GetEnvironmentVariable(SqlFactAttribute.Variable) is not null)
        {
            _database = new TestDatabase();
            _repository = await _database.CreateRepositoryAsync();
        }
    }

    public async Task DisposeAsync()
    {
        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }

    [SqlFact]
    public async Task A_reading_sent_twice_is_saved_once()
    {
        var reading = ReadingAt(0);

        Assert.True(await _repository.SaveReadingAsync(Pump, reading));
        Assert.False(await _repository.SaveReadingAsync(Pump, reading));

        Assert.Equal([reading], await _repository.GetLatestReadingsAsync(Pump, 10));
    }

    [SqlFact]
    public async Task Starting_again_keeps_existing_readings()
    {
        await _repository.SaveReadingAsync(Pump, ReadingAt(0));

        var restarted = await _database.CreateRepositoryAsync();

        Assert.Single(await restarted.GetLatestReadingsAsync(Pump, 10));
    }

    [SqlFact]
    public async Task Only_one_alert_of_a_kind_can_be_open()
    {
        Assert.True(await _repository.OpenAlertAsync(Pump, FaultKind.Overload, "first", Start));
        Assert.False(await _repository.OpenAlertAsync(Pump, FaultKind.Overload, "second", Start));
        Assert.True(await _repository.OpenAlertAsync(Pump, FaultKind.PhaseLoss, "other kind", Start));

        Assert.True(await _repository.CloseAlertAsync(Pump, FaultKind.Overload, Start.AddSeconds(5)));
        Assert.True(await _repository.OpenAlertAsync(Pump, FaultKind.Overload, "again", Start.AddSeconds(9)));
    }

    [SqlFact]
    public async Task The_database_itself_refuses_a_second_open_alert()
    {
        const string insert =
            "INSERT INTO alerts (motor_id, kind, message, opened_at) VALUES ('pump-1', 'Overload', '', SYSUTCDATETIME())";
        await using var connection = new SqlConnection(_database.ConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(insert, connection);
        await command.ExecuteNonQueryAsync();

        await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync());
    }

    [SqlFact]
    public async Task A_quiet_motor_goes_offline_once_and_recovers()
    {
        await _repository.SaveReadingAsync(Pump, ReadingAt(0));

        // Motors that have never reported don't count as offline.
        Assert.Equal(0, await _repository.OpenOfflineAlertsAsync(Start.AddSeconds(14), TimeSpan.FromSeconds(15)));
        Assert.Equal(1, await _repository.OpenOfflineAlertsAsync(Start.AddSeconds(16), TimeSpan.FromSeconds(15)));
        Assert.Equal(0, await _repository.OpenOfflineAlertsAsync(Start.AddSeconds(21), TimeSpan.FromSeconds(15)));
        Assert.Equal("offline", (await PumpStatusAsync(21)).State);

        await Processor().ProcessAsync(await PumpAsync(), ReadingAt(22));

        Assert.Equal("running", (await PumpStatusAsync(22)).State);
    }

    [SqlFact]
    public async Task A_fault_opens_and_closes_an_alert()
    {
        var pump = await PumpAsync();
        for (var second = 0; second < 5; second++)
        {
            await Processor().ProcessAsync(pump, ReadingAt(second, amps: 40));
        }
        var status = await PumpStatusAsync(5);
        Assert.Equal("fault", status.State);
        Assert.Equal(FaultKind.Overload, Assert.Single(status.ActiveAlerts).Kind);

        for (var second = 5; second < 10; second++)
        {
            await Processor().ProcessAsync(pump, ReadingAt(second));
        }
        Assert.Equal("running", (await PumpStatusAsync(10)).State);
        var alert = Assert.Single((await _repository.GetDashboardAsync(Start.AddSeconds(10), TimeSpan.FromMinutes(5))).RecentAlerts);
        Assert.Equal((Start.AddSeconds(4), Start.AddSeconds(9)), (alert.OpenedAt, alert.ClosedAt));
    }

    [SqlFact]
    public async Task History_is_averaged_into_five_second_steps()
    {
        for (var second = 0; second < 10; second++)
        {
            await _repository.SaveReadingAsync(Pump, ReadingAt(second, amps: second < 5 ? 10 : 20));
        }

        var history = (await PumpStatusAsync(10)).History;

        Assert.Equal([10m, 20m], history.Select(reading => reading.AmpsA));
        Assert.Equal([Start, Start.AddSeconds(5)], history.Select(reading => reading.RecordedAt));
    }

    [SqlFact]
    public async Task Old_readings_are_deleted()
    {
        await _repository.SaveReadingAsync(Pump, ReadingAt(0));
        await _repository.SaveReadingAsync(Pump, ReadingAt(60));

        Assert.Equal(1, await _repository.DeleteReadingsBeforeAsync(Start.AddSeconds(30)));
        Assert.Single(await _repository.GetLatestReadingsAsync(Pump, 10));
    }

    private ReadingProcessor Processor() => new(_repository, NullLogger<ReadingProcessor>.Instance);

    private async Task<Motor> PumpAsync() => (await _repository.GetMotorsAsync()).Single(motor => motor.Id == Pump);

    private async Task<MotorStatus> PumpStatusAsync(int second) =>
        (await _repository.GetDashboardAsync(Start.AddSeconds(second), TimeSpan.FromMinutes(5)))
            .Motors.Single(status => status.Motor.Id == Pump);

    private static Reading ReadingAt(int second, decimal amps = 25) =>
        new(Start.AddSeconds(second), amps, amps, amps, 60);
}
