using System.Buffers;
using System.Text;
using MotorWatch.Service;

namespace MotorWatch.Tests;

public class ReadingMessageTests
{
    private static readonly DateTime Now = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_valid_message_is_read()
    {
        const string json =
            """{"recordedAt":"2026-01-01T05:00:00.1239-07:00","ampsA":8.1,"ampsB":8.2,"ampsC":8.3,"temperatureC":61.5}""";

        Assert.True(TryParse(json, out var reading, out _));

        // Converted to UTC, and cut to the milliseconds the database keeps
        Assert.Equal(new Reading(Now.AddMilliseconds(123), 8.1m, 8.2m, 8.3m, 61.5m), reading);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("""{"recordedAt":"2026-01-01T12:00:00Z","ampsA":8,"ampsB":8,"temperatureC":60}""")] // no phase C
    [InlineData("""{"recordedAt":"2026-01-01T12:00:00Z","ampsA":-1,"ampsB":8,"ampsC":8,"temperatureC":60}""")]
    [InlineData("""{"recordedAt":"2026-01-01T12:00:00Z","ampsA":8,"ampsB":8,"ampsC":8,"temperatureC":900}""")]
    [InlineData("""{"recordedAt":"2026-01-01T12:05:00Z","ampsA":8,"ampsB":8,"ampsC":8,"temperatureC":60}""")] // future
    public void A_bad_message_is_rejected(string json)
    {
        Assert.False(TryParse(json, out _, out var problem));
        Assert.NotEmpty(problem!);
    }

    [Fact]
    public void The_motor_comes_from_the_topic() =>
        Assert.Equal("pump-1", ReadingMessage.MotorId("motorwatch/pump-1/readings"));

    private static bool TryParse(string json, out Reading? reading, out string? problem) =>
        ReadingMessage.TryParse(new ReadOnlySequence<byte>(Encoding.UTF8.GetBytes(json)), Now, out reading, out problem);
}
