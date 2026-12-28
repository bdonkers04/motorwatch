using Microsoft.Data.SqlClient;
using MotorWatch.Service.Data;

namespace MotorWatch.Service;

/// <summary>Watches for motors that stop reporting, and clears out old readings.</summary>
public sealed class MaintenanceWorker(
    MotorRepository repository, TimeProvider time, ILogger<MaintenanceWorker> logger) : BackgroundService
{
    public static readonly TimeSpan OfflineAfter = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan KeepReadingsFor = TimeSpan.FromDays(7);
    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan CleanEvery = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var nextCleanup = DateTime.MinValue;
        using var timer = new PeriodicTimer(CheckEvery);
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                var now = time.GetUtcNow().UtcDateTime;
                await repository.OpenOfflineAlertsAsync(now, OfflineAfter);
                if (now >= nextCleanup)
                {
                    await repository.DeleteReadingsBeforeAsync(now - KeepReadingsFor);
                    nextCleanup = now + CleanEvery;
                }
            }
            catch (SqlException ex)
            {
                logger.LogError("Maintenance failed, trying again: {Problem}", ex.Message);
            }
        }
    }
}
