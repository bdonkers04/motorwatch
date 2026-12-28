using Dapper;

namespace MotorWatch.Service.Data;

/// <summary>All of the SQL that the running service uses.</summary>
public sealed class MotorRepository(Database database)
{
    private const string ReadingColumns =
        """
        recorded_at AS RecordedAt, amps_a AS AmpsA, amps_b AS AmpsB, amps_c AS AmpsC, temperature_c AS TemperatureC
        """;

    private const string AlertColumns =
        "id AS Id, motor_id AS MotorId, kind AS Kind, message AS Message, opened_at AS OpenedAt, closed_at AS ClosedAt";

    public async Task<List<Motor>> GetMotorsAsync()
    {
        await using var connection = await database.OpenAsync();
        var motors = await connection.QueryAsync<Motor>(
            """
            SELECT id AS Id, name AS Name, location AS Location, rated_amps AS RatedAmps,
                   service_factor AS ServiceFactor, max_temperature_c AS MaxTemperatureC
            FROM motors
            ORDER BY rated_amps DESC
            """);
        return motors.ToList();
    }

    /// <summary>Saves a reading. Returns false if it was already saved, because MQTT can deliver a message twice.</summary>
    public async Task<bool> SaveReadingAsync(string motorId, Reading reading)
    {
        await using var connection = await database.OpenAsync();
        var rows = await connection.ExecuteAsync(
            """
            INSERT INTO readings (motor_id, recorded_at, amps_a, amps_b, amps_c, temperature_c)
            SELECT @motorId, @RecordedAt, @AmpsA, @AmpsB, @AmpsC, @TemperatureC
            WHERE NOT EXISTS (SELECT 1 FROM readings WHERE motor_id = @motorId AND recorded_at = @RecordedAt)
            """,
            new
            {
                motorId,
                reading.RecordedAt,
                reading.AmpsA,
                reading.AmpsB,
                reading.AmpsC,
                reading.TemperatureC,
            });
        return rows > 0;
    }

    public async Task<List<Reading>> GetLatestReadingsAsync(string motorId, int count)
    {
        await using var connection = await database.OpenAsync();
        var readings = await connection.QueryAsync<Reading>(
            $"SELECT TOP (@count) {ReadingColumns} FROM readings WHERE motor_id = @motorId ORDER BY recorded_at DESC",
            new { motorId, count });
        return readings.ToList();
    }

    /// <summary>Opens an alert, unless one of the same kind is already open.</summary>
    public async Task<bool> OpenAlertAsync(string motorId, FaultKind kind, string message, DateTime at)
    {
        await using var connection = await database.OpenAsync();
        var rows = await connection.ExecuteAsync(
            """
            INSERT INTO alerts (motor_id, kind, message, opened_at)
            SELECT @motorId, @kind, @message, @at
            WHERE NOT EXISTS (
                SELECT 1 FROM alerts WHERE motor_id = @motorId AND kind = @kind AND closed_at IS NULL)
            """,
            new { motorId, kind = kind.ToString(), message, at });
        return rows > 0;
    }

    public async Task<bool> CloseAlertAsync(string motorId, FaultKind kind, DateTime at)
    {
        await using var connection = await database.OpenAsync();
        var rows = await connection.ExecuteAsync(
            "UPDATE alerts SET closed_at = @at WHERE motor_id = @motorId AND kind = @kind AND closed_at IS NULL",
            new { motorId, kind = kind.ToString(), at });
        return rows > 0;
    }

    /// <summary>Opens an alert for every motor that has reported before but has now gone quiet.</summary>
    public async Task<int> OpenOfflineAlertsAsync(DateTime now, TimeSpan silence)
    {
        await using var connection = await database.OpenAsync();
        return await connection.ExecuteAsync(
            """
            INSERT INTO alerts (motor_id, kind, message, opened_at)
            SELECT m.id, @kind, @message, @now
            FROM motors m
            CROSS APPLY (SELECT MAX(recorded_at) AS last_seen FROM readings WHERE motor_id = m.id) r
            WHERE r.last_seen < @cutoff
              AND NOT EXISTS (
                SELECT 1 FROM alerts WHERE motor_id = m.id AND kind = @kind AND closed_at IS NULL)
            """,
            new
            {
                kind = nameof(FaultKind.Offline),
                message = $"No readings for more than {silence.TotalSeconds:0} seconds.",
                now,
                cutoff = now - silence,
            });
    }

    /// <summary>Deletes old readings a few thousand at a time, so new ones aren't held up.</summary>
    public async Task<int> DeleteReadingsBeforeAsync(DateTime cutoff)
    {
        const int batchSize = 4000;
        await using var connection = await database.OpenAsync();
        var total = 0;
        int deleted;
        do
        {
            deleted = await connection.ExecuteAsync(
                "DELETE TOP (@batchSize) FROM readings WHERE recorded_at < @cutoff", new { batchSize, cutoff });
            total += deleted;
        }
        while (deleted == batchSize);
        return total;
    }

    public async Task<Dashboard> GetDashboardAsync(DateTime now, TimeSpan historyLength)
    {
        var motors = await GetMotorsAsync();
        await using var connection = await database.OpenAsync();
        await using var results = await connection.QueryMultipleAsync(
            $"""
            -- The latest reading for each motor
            SELECT m.id AS MotorId, r.*
            FROM motors m
            CROSS APPLY (
                SELECT TOP (1) {ReadingColumns} FROM readings WHERE motor_id = m.id ORDER BY recorded_at DESC) r;

            -- History for the charts, averaged into five-second steps
            SELECT motor_id AS MotorId,
                   DATE_BUCKET(second, 5, recorded_at) AS RecordedAt,
                   CAST(AVG(amps_a) AS decimal(7, 2)) AS AmpsA,
                   CAST(AVG(amps_b) AS decimal(7, 2)) AS AmpsB,
                   CAST(AVG(amps_c) AS decimal(7, 2)) AS AmpsC,
                   CAST(AVG(temperature_c) AS decimal(5, 1)) AS TemperatureC
            FROM readings
            WHERE recorded_at >= @since
            GROUP BY motor_id, DATE_BUCKET(second, 5, recorded_at)
            ORDER BY RecordedAt;

            SELECT {AlertColumns} FROM alerts WHERE closed_at IS NULL ORDER BY opened_at DESC;

            SELECT TOP (10) {AlertColumns} FROM alerts ORDER BY opened_at DESC, id DESC;
            """,
            new { since = now - historyLength });

        var latest = (await results.ReadAsync<MotorReading>()).ToDictionary(row => row.MotorId, row => row.ToReading());
        var history = (await results.ReadAsync<MotorReading>()).ToLookup(row => row.MotorId, row => row.ToReading());
        var active = (await results.ReadAsync<Alert>()).ToLookup(alert => alert.MotorId);
        var recent = (await results.ReadAsync<Alert>()).ToList();

        var statuses = motors.Select(motor =>
        {
            var reading = latest.GetValueOrDefault(motor.Id);
            var alerts = active[motor.Id].ToList();
            return new MotorStatus(motor, State(motor, reading, alerts), reading, history[motor.Id].ToList(), alerts);
        });
        return new Dashboard(now, statuses.ToList(), recent);
    }

    private static string State(Motor motor, Reading? latest, List<Alert> alerts)
    {
        if (latest is null)
        {
            return "no data";
        }
        if (alerts.Any(alert => alert.Kind == FaultKind.Offline))
        {
            return "offline";
        }
        if (alerts.Count > 0)
        {
            return "fault";
        }
        return FaultDetector.IsRunning(motor, latest) ? "running" : "stopped";
    }

    private sealed record MotorReading(
        string MotorId, DateTime RecordedAt, decimal AmpsA, decimal AmpsB, decimal AmpsC, decimal TemperatureC)
    {
        public Reading ToReading() => new(RecordedAt, AmpsA, AmpsB, AmpsC, TemperatureC);
    }
}
