using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace MotorWatch.Service;

/// <summary>Turns an MQTT message into a reading, and rejects anything that doesn't make sense.</summary>
public static class ReadingMessage
{
    public const string TopicFilter = "motorwatch/+/readings";

    private static readonly TimeSpan MaxClockDrift = TimeSpan.FromMinutes(1);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
    };

    private sealed record Payload(
        DateTimeOffset RecordedAt, decimal AmpsA, decimal AmpsB, decimal AmpsC, decimal TemperatureC);

    /// <summary>The motor's ID is the middle part of the topic: motorwatch/{motorId}/readings.</summary>
    public static string MotorId(string topic) => topic.Split('/')[1];

    public static bool TryParse(
        ReadOnlySequence<byte> body,
        DateTime now,
        [NotNullWhen(true)] out Reading? reading,
        [NotNullWhen(false)] out string? problem)
    {
        reading = null;
        problem = null;
        Payload? payload;
        try
        {
            var json = new Utf8JsonReader(body);
            payload = JsonSerializer.Deserialize<Payload>(ref json, Json);
        }
        catch (JsonException ex)
        {
            problem = $"invalid JSON: {ex.Message}";
            return false;
        }

        if (payload is null)
        {
            problem = "empty message";
        }
        else if (payload.RecordedAt.UtcDateTime > now + MaxClockDrift)
        {
            problem = $"recorded in the future: {payload.RecordedAt:O}";
        }
        else if (new[] { payload.AmpsA, payload.AmpsB, payload.AmpsC }.Any(amps => amps is < 0 or > 10_000))
        {
            problem = "current is out of range";
        }
        else if (payload.TemperatureC is < -50 or > 500)
        {
            problem = "temperature is out of range";
        }
        if (problem is not null)
        {
            return false;
        }

        // The database stores milliseconds. Matching that here keeps duplicate checks exact.
        var recordedAt = payload!.RecordedAt.UtcDateTime;
        recordedAt = recordedAt.AddTicks(-(recordedAt.Ticks % TimeSpan.TicksPerMillisecond));
        reading = new Reading(recordedAt, payload.AmpsA, payload.AmpsB, payload.AmpsC, payload.TemperatureC);
        return true;
    }
}
