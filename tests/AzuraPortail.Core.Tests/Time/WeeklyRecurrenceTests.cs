using AzuraPortail.Core.Time;
using Xunit;
using static AzuraPortail.Core.Tests.Time.StationClockTests;

namespace AzuraPortail.Core.Tests.Time;

public sealed class WeeklyRecurrenceTests
{
    private static readonly StationClock _paris = Clock("Europe/Paris");

    [Fact]
    public void Local_hour_stays_the_same_across_a_time_change()
    {
        var mondays = new WeeklyRecurrence([DayOfWeek.Monday], new TimeOnly(8, 0));

        var occurrences = mondays.Occurrences(_paris, Utc("2026-03-23T00:00:00Z"), Utc("2026-04-01T00:00:00Z"));

        Assert.Equal(
            [Utc("2026-03-23T07:00:00Z"), Utc("2026-03-30T06:00:00Z")],
            occurrences.Select(o => o.Utc));
    }

    [Fact]
    public void Missing_hour_is_played_once_at_three_with_a_warning()
    {
        var nightly = Daily(new TimeOnly(2, 30));

        var occurrence = Assert.Single(
            nightly.Occurrences(_paris, Utc("2026-03-28T23:00:00Z"), Utc("2026-03-29T22:00:00Z")));

        Assert.Equal(
            new Occurrence(new DateOnly(2026, 3, 29), Utc("2026-03-29T01:00:00Z"), LocalTimeAdjustment.ShiftedAfterGap),
            occurrence);
    }

    [Fact]
    public void Repeated_hour_is_played_once_at_the_first_pass()
    {
        var nightly = Daily(new TimeOnly(2, 30));

        var occurrence = Assert.Single(
            nightly.Occurrences(_paris, Utc("2026-10-24T22:00:00Z"), Utc("2026-10-25T23:00:00Z")));

        Assert.Equal(Utc("2026-10-25T00:30:00Z"), occurrence.Utc);
    }

    [Fact]
    public void Day_is_the_local_one_just_after_midnight()
    {
        var sundays = new WeeklyRecurrence([DayOfWeek.Sunday], new TimeOnly(0, 30));

        var occurrence = Assert.Single(
            sundays.Occurrences(_paris, Utc("2026-07-01T00:00:00Z"), Utc("2026-07-08T00:00:00Z")));

        // Dimanche 5 juillet 0h30 à Paris, encore samedi en UTC.
        Assert.Equal(new DateOnly(2026, 7, 5), occurrence.Date);
        Assert.Equal(Utc("2026-07-04T22:30:00Z"), occurrence.Utc);
    }

    [Fact]
    public void Validity_dates_are_included()
    {
        var bounded = new WeeklyRecurrence(
            Enum.GetValues<DayOfWeek>(), new TimeOnly(12, 0), new DateOnly(2026, 5, 4), new DateOnly(2026, 5, 6));

        var occurrences = bounded.Occurrences(_paris, Utc("2026-05-01T00:00:00Z"), Utc("2026-06-01T00:00:00Z"));

        Assert.Equal([4, 5, 6], occurrences.Select(o => o.Date.Day));
    }

    [Fact]
    public void Consecutive_ranges_neither_lose_nor_repeat_an_occurrence()
    {
        var daily = Daily(new TimeOnly(8, 0));
        var limit = Utc("2026-05-05T06:00:00Z");

        Assert.Empty(daily.Occurrences(_paris, limit.AddHours(-1), limit));
        Assert.Single(daily.Occurrences(_paris, limit, limit.AddHours(1)));
    }

    [Fact]
    public void Empty_days_and_reversed_validity_are_refused()
    {
        Assert.Throws<ArgumentException>(() => new WeeklyRecurrence([], TimeOnly.MinValue));
        Assert.Throws<ArgumentException>(() => new WeeklyRecurrence(
            [DayOfWeek.Monday], TimeOnly.MinValue, new DateOnly(2026, 2, 1), new DateOnly(2026, 1, 1)));
    }

    private static WeeklyRecurrence Daily(TimeOnly time) => new(Enum.GetValues<DayOfWeek>(), time);
}
