using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using MotorWatch.Service;
using MQTTnet;
using MQTTnet.Protocol;
using MQTTnet.Server;

namespace MotorWatch.Tests;

/// <summary>Sends real MQTT messages through a real broker, and checks what the API reports.</summary>
public class EndToEndTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    [SqlFact]
    public async Task A_phase_loss_sent_over_mqtt_reaches_the_dashboard()
    {
        var port = FreePort();
        using var broker = new MqttServerFactory().CreateMqttServer(new MqttServerOptionsBuilder()
            .WithDefaultEndpoint()
            .WithDefaultEndpointBoundIPAddress(IPAddress.Loopback)
            .WithDefaultEndpointPort(port)
            .Build());
        var subscribed = new TaskCompletionSource();
        broker.ClientSubscribedTopicAsync += _ =>
        {
            subscribed.TrySetResult();
            return Task.CompletedTask;
        };
        await broker.StartAsync();

        await using var database = new TestDatabase();
        await using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseSetting("ConnectionStrings:MotorWatch", database.ConnectionString);
            host.UseSetting("Mqtt:Host", "127.0.0.1");
            host.UseSetting("Mqtt:Port", port.ToString());
        });
        using var http = app.CreateClient();
        await subscribed.Task.WaitAsync(TimeSpan.FromSeconds(30));

        using var device = new MqttClientFactory().CreateMqttClient();
        await device.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", port).Build());

        // Bad messages come first, to show that they don't stop the good ones.
        await PublishAsync(device, "pump-1", "not json");
        await PublishAsync(device, "no-such-motor", "{}");
        var start = DateTimeOffset.UtcNow.AddSeconds(-5);
        for (var second = 0; second < 5; second++)
        {
            await PublishAsync(device, "pump-1", JsonSerializer.Serialize(
                new { recordedAt = start.AddSeconds(second), ampsA = 30, ampsB = 0, ampsC = 30, temperatureC = 70 }));
        }

        var pump = await WaitForFaultAsync(http);

        Assert.Equal(FaultKind.PhaseLoss, Assert.Single(pump.ActiveAlerts).Kind);
        Assert.Contains("Phase B", pump.ActiveAlerts[0].Message);
        await broker.StopAsync();
    }

    private static Task PublishAsync(IMqttClient device, string motorId, string json) =>
        device.PublishStringAsync($"motorwatch/{motorId}/readings", json, MqttQualityOfServiceLevel.AtLeastOnce);

    private static async Task<MotorStatus> WaitForFaultAsync(HttpClient http)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            var dashboard = await http.GetFromJsonAsync<Dashboard>("/api/dashboard", Json);
            var pump = dashboard!.Motors.Single(status => status.Motor.Id == "pump-1");
            if (pump.State == "fault")
            {
                return pump;
            }
            await Task.Delay(200);
        }
        throw new TimeoutException("The fault never reached the dashboard.");
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
