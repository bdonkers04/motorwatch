using System.Diagnostics;
using System.Text.Json;
using MotorWatch.Simulator;
using MQTTnet;
using MQTTnet.Protocol;

// Usage: dotnet run -- [host] [port]
var host = args.ElementAtOrDefault(0) ?? "localhost";
var port = int.Parse(args.ElementAtOrDefault(1) ?? "1883");

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.Cancel();
};

SimulatedMotor[] motors =
[
    new("pump-1", ratedAmps: 32, load: 0.80, Random.Shared),
    new("compressor-1", ratedAmps: 27, load: 0.85, Random.Shared),
    new("fan-1", ratedAmps: 11, load: 0.75, Random.Shared),
    new("conveyor-1", ratedAmps: 9, load: 0.80, Random.Shared),
];

using var client = new MqttClientFactory().CreateMqttClient();
var options = new MqttClientOptionsBuilder().WithTcpServer(host, port).Build();
var clock = Stopwatch.StartNew();
using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));

try
{
    do
    {
        try
        {
            if (!client.IsConnected)
            {
                await client.ConnectAsync(options, stop.Token);
                Console.WriteLine($"Sending readings to {host}:{port}. Press Ctrl+C to stop.");
            }
            foreach (var motor in motors)
            {
                if (motor.Next(Scenario.At(motor.Id, clock.Elapsed), DateTimeOffset.UtcNow) is { } sample)
                {
                    await client.PublishStringAsync(
                        $"motorwatch/{motor.Id}/readings",
                        JsonSerializer.Serialize(sample, JsonSerializerOptions.Web),
                        MqttQualityOfServiceLevel.AtLeastOnce,
                        cancellationToken: stop.Token);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Console.WriteLine($"Could not reach the broker, trying again: {ex.Message}");
        }
    }
    while (await timer.WaitForNextTickAsync(stop.Token));
}
catch (OperationCanceledException)
{
    Console.WriteLine("Stopped.");
}
