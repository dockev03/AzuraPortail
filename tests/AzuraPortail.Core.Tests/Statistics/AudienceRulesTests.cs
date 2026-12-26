using AzuraPortail.Core.Statistics;
using AzuraPortail.Core.Time;
using Xunit;

namespace AzuraPortail.Core.Tests.Statistics;

/// <summary>Statistiques d'audience (PIL-01). Paris : été le 29 mars 2026, hiver le 25 octobre 2026.</summary>
public sealed class AudienceRulesTests
{
    private static readonly StationClock _clock = StationClock.TryCreate("Europe/Paris", TimeProvider.System)!;

    private static DateTimeOffset Utc(int month, int day, int hour, int minute = 0, int second = 0) =>
        new(2026, month, day, hour, minute, second, TimeSpan.Zero);

    private static List<AudiencePoint> Points(DateTimeOffset start, params int[] listeners) =>
        [.. listeners.Select((n, i) => new AudiencePoint(start.AddSeconds(30 * i), n))];

    [Fact]
    public void The_spring_day_has_no_two_o_clock_hour()
    {
        var hours = AudienceRules.Hours(_clock, new(2026, 3, 29)).ToList();

        Assert.Equal(23, hours.Count);
        Assert.DoesNotContain(hours, h => h.Hour == 2);
        Assert.Equal(TimeSpan.FromHours(23), hours[^1].End - hours[0].Start);
    }

    [Fact]
    public void The_repeated_hour_of_autumn_lasts_two_real_hours()
    {
        var hours = AudienceRules.Hours(_clock, new(2026, 10, 25)).ToList();

        Assert.Equal(24, hours.Count);
        var two = hours.Single(h => h.Hour == 2);
        Assert.Equal(TimeSpan.FromHours(2), two.End - two.Start);
        Assert.Equal(TimeSpan.FromHours(25), hours[^1].End - hours[0].Start);
    }

    [Theory]
    // 8h à Paris le 1er avril (UTC+2) : la semaine d'avant, le 25 mars, 8h vaut 7h UTC.
    [InlineData(4, 1, 6, 3, 25, 7)]
    // 8h à Paris le 28 octobre (UTC+1) : la semaine d'avant, le 21 octobre, 8h vaut 6h UTC.
    [InlineData(10, 28, 7, 10, 21, 6)]
    public void The_week_before_keeps_the_local_hour_across_a_time_change(
        int month, int day, int hour, int beforeMonth, int beforeDay, int beforeHour)
    {
        var (start, end) = AudienceRules.WeeksBefore(
            _clock, Utc(month, day, hour), Utc(month, day, hour + 1), 1);

        Assert.Equal(Utc(beforeMonth, beforeDay, beforeHour), start);
        Assert.Equal(Utc(beforeMonth, beforeDay, beforeHour + 1), end);
    }

    [Fact]
    public void A_slot_over_midnight_is_compared_with_the_same_two_days()
    {
        // 23h30 le 10 juin à 0h30 le 11, heure de Paris.
        var (start, end) = AudienceRules.WeeksBefore(_clock, Utc(6, 10, 21, 30), Utc(6, 10, 22, 30), 2);

        Assert.Equal(Utc(5, 27, 21, 30), start);
        Assert.Equal(Utc(5, 27, 22, 30), end);
    }

    [Fact]
    public void A_week_whose_hour_did_not_exist_gives_no_figure()
    {
        // 2h à 3h le 5 avril, comparé au 29 mars où cette heure a été sautée.
        var (start, end) = AudienceRules.WeeksBefore(_clock, Utc(4, 5, 0), Utc(4, 5, 1), 1);

        var measure = AudienceRules.Measure(Points(Utc(3, 29, 1), 9, 9), start, end);

        Assert.Null(measure.Average);
    }

    [Fact]
    public void Average_and_maximum_come_from_the_readings_inside_the_period()
    {
        var start = Utc(6, 10, 6);
        var points = Points(start.AddSeconds(-30), 50, 2, 3, 3, 4, 60);

        var measure = AudienceRules.Measure(points, start, start.AddMinutes(2));

        Assert.Equal(3, measure.Average);
        Assert.Equal(4, measure.Maximum);
        Assert.Equal((4, 4), (measure.Taken, measure.Expected));
        Assert.False(measure.IsIncomplete);
    }

    [Fact]
    public void Without_readings_the_figure_is_unknown_never_zero()
    {
        var measure = AudienceRules.Measure([], Utc(6, 10, 6), Utc(6, 10, 7));

        Assert.Null(measure.Average);
        Assert.Null(measure.Maximum);
        Assert.Equal((0, 120), (measure.Taken, measure.Expected));
    }

    [Fact]
    public void A_sound_shorter_than_the_reading_rhythm_takes_the_nearest_one()
    {
        var start = Utc(6, 10, 6, 0, 5);

        var measure = AudienceRules.Measure(Points(Utc(6, 10, 6), 7), start, start.AddSeconds(20));

        Assert.Equal(7, measure.Average);
    }

    [Fact]
    public void A_week_covered_less_than_half_is_left_out_of_the_reference()
    {
        var reference = AudienceRules.Reference(
        [
            new AudienceMeasure(4, 5, 120, 120),
            new AudienceMeasure(6, 7, 60, 120),
            new AudienceMeasure(90, 90, 59, 120),
            new AudienceMeasure(null, null, 0, 120),
        ]);

        Assert.Equal(5, reference.Average);
        Assert.Equal(2, reference.Weeks);
    }
}
