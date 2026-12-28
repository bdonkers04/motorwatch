using MotorWatch.Service.Data;

namespace MotorWatch.Service;

/// <summary>Saves each reading, then opens or closes alerts based on what the latest readings show.</summary>
public sealed class ReadingProcessor(MotorRepository repository, ILogger<ReadingProcessor> logger)
{
    public async Task ProcessAsync(Motor motor, Reading reading)
    {
        if (!await repository.SaveReadingAsync(motor.Id, reading))
        {
            logger.LogDebug("Ignored a duplicate reading from {Motor}", motor.Id);
        }

        // Check for faults even on a duplicate. If the service stopped between saving a reading and
        // checking it, the broker sends it again, and this finishes the job.
        var latest = await repository.GetLatestReadingsAsync(motor.Id, FaultDetector.WindowSize);
        var at = latest[0].RecordedAt;

        if (await repository.CloseAlertAsync(motor.Id, FaultKind.Offline, at))
        {
            logger.LogInformation("{Motor} is back online", motor.Id);
        }
        foreach (var change in FaultDetector.Evaluate(motor, latest))
        {
            if (change.IsActive && await repository.OpenAlertAsync(motor.Id, change.Kind, change.Message, at))
            {
                logger.LogWarning("{Motor} {Kind}: {Message}", motor.Id, change.Kind, change.Message);
            }
            else if (!change.IsActive && await repository.CloseAlertAsync(motor.Id, change.Kind, at))
            {
                logger.LogInformation("{Motor} {Kind} cleared", motor.Id, change.Kind);
            }
        }
    }
}
