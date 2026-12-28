using Microsoft.Data.SqlClient;
using MotorWatch.Service.Data;
using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Protocol;

namespace MotorWatch.Service;

public sealed class MqttOptions
{
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 1883;
}

/// <summary>Receives readings from the MQTT broker, and reconnects whenever the connection drops.</summary>
public sealed class MqttListener(
    MqttOptions options,
    MotorRepository repository,
    ReadingProcessor processor,
    TimeProvider time,
    ILogger<MqttListener> logger) : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var motors = (await repository.GetMotorsAsync()).ToDictionary(motor => motor.Id);

        var factory = new MqttClientFactory();
        using var client = factory.CreateMqttClient();
        client.ApplicationMessageReceivedAsync += message => ReceiveAsync(message, motors, ct);

        // A fixed client ID and a session that outlives the connection mean the broker keeps
        // messages for us while the service restarts.
        var connection = new MqttClientOptionsBuilder()
            .WithTcpServer(options.Host, options.Port)
            .WithProtocolVersion(MqttProtocolVersion.V500)
            .WithClientId("motorwatch-service")
            .WithCleanStart(false)
            .WithSessionExpiryInterval((uint)TimeSpan.FromHours(1).TotalSeconds)
            .Build();

        while (!ct.IsCancellationRequested)
        {
            if (!client.IsConnected)
            {
                try
                {
                    await client.ConnectAsync(connection, ct);
                    await client.SubscribeAsync(
                        ReadingMessage.TopicFilter, MqttQualityOfServiceLevel.AtLeastOnce, ct);
                    logger.LogInformation("Connected to MQTT at {Host}:{Port}", options.Host, options.Port);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    logger.LogWarning("Could not connect to MQTT, trying again: {Problem}", ex.Message);
                }
            }
            await Task.Delay(RetryDelay, ct);
        }
    }

    private async Task ReceiveAsync(
        MqttApplicationMessageReceivedEventArgs message, Dictionary<string, Motor> motors, CancellationToken ct)
    {
        // Acknowledge only once the reading is saved. Until then, the broker keeps its copy.
        message.AutoAcknowledge = false;

        var motorId = ReadingMessage.MotorId(message.ApplicationMessage.Topic);
        if (!motors.TryGetValue(motorId, out var motor))
        {
            logger.LogWarning("Ignored a reading from unknown motor {Motor}", motorId);
        }
        else if (!ReadingMessage.TryParse(
            message.ApplicationMessage.Payload, time.GetUtcNow().UtcDateTime, out var reading, out var problem))
        {
            logger.LogWarning("Ignored a bad reading from {Motor}: {Problem}", motorId, problem);
        }
        else
        {
            await ProcessUntilSavedAsync(motor, reading, ct);
        }

        await message.AcknowledgeAsync(ct);
    }

    /// <summary>If the database is down, wait for it instead of losing the reading.</summary>
    private async Task ProcessUntilSavedAsync(Motor motor, Reading reading, CancellationToken ct)
    {
        while (true)
        {
            try
            {
                await processor.ProcessAsync(motor, reading);
                return;
            }
            catch (SqlException ex)
            {
                logger.LogError("Could not save a reading, trying again: {Problem}", ex.Message);
                await Task.Delay(RetryDelay, ct);
            }
        }
    }
}
