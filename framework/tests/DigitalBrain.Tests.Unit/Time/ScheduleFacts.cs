using DigitalBrain.Time;

namespace DigitalBrain.Tests.Unit.Time;

public sealed class ScheduleFacts
{
    [Fact]
    public void ParsesValidGrammarAndRefusesInvalidSchedules()
    {
        foreach (var (text, kind, minutes) in new[]
        {
            ("07:00", ScheduleKind.Daily, 24 * 60),
            ("Mon 00:00", ScheduleKind.Weekly, 7 * 24 * 60),
            ("every 5m", ScheduleKind.Interval, 5),
            ("every 2h", ScheduleKind.Interval, 120),
        })
        {
            var s = Schedule.Parse(text);
            Assert.Equal(kind, s.Kind);
            Assert.Equal(TimeSpan.FromMinutes(minutes), s.Period);
        }

        foreach (var invalid in new[] { "7:00pm", "every 30s", "every 0m", "Monday 00:00", "mon 00:00", "", "07:00\n", "Mon 09:00\n", "every 5m\n" })
        {
            Assert.Throws<FormatException>(() => Schedule.Parse(invalid));
        }
    }

    [Fact]
    public void NextAfter_ComputesDailyWeeklyAndIntervalOccurrences()
    {
        var daily = Schedule.Parse("07:00");
        Assert.Equal(new DateTimeOffset(2026, 11, 5, 7, 0, 0, TimeSpan.Zero), daily.NextAfter(new DateTimeOffset(2026, 11, 4, 8, 0, 0, TimeSpan.Zero)));
        Assert.Equal(new DateTimeOffset(2026, 11, 5, 7, 0, 0, TimeSpan.Zero), daily.NextAfter(new DateTimeOffset(2026, 11, 4, 7, 0, 0, TimeSpan.Zero)));

        var weekly = Schedule.Parse("Mon 00:00");
        Assert.Equal(new DateTimeOffset(2026, 11, 9, 0, 0, 0, TimeSpan.Zero), weekly.NextAfter(new DateTimeOffset(2026, 11, 4, 0, 0, 0, TimeSpan.Zero)));
        Assert.Equal(new DateTimeOffset(2026, 11, 16, 0, 0, 0, TimeSpan.Zero), weekly.NextAfter(new DateTimeOffset(2026, 11, 9, 0, 0, 0, TimeSpan.Zero)));
        Assert.Equal(new DateTimeOffset(2026, 11, 9, 0, 0, 0, TimeSpan.Zero), weekly.NextAfter(new DateTimeOffset(2026, 11, 8, 12, 0, 0, TimeSpan.Zero)));

        var now = new DateTimeOffset(2026, 11, 4, 8, 0, 0, TimeSpan.Zero);
        Assert.Equal(now.AddMinutes(5), Schedule.Parse("every 5m").NextAfter(now));
    }
}
