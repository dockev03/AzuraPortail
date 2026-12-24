using System.Globalization;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Core.Time;
using Xunit;
using static AzuraPortail.Core.Tests.Time.StationClockTests;

namespace AzuraPortail.Core.Tests.Schedules;

public sealed class ScheduleRulesTests
{
    private static readonly Guid _show = Guid.NewGuid();
    private static readonly StationClock _paris = Clock("Europe/Paris");

    /// <summary>Musique H24, chaque jour de minuit à minuit.</summary>
    private static readonly SlotContent[] _music =
        [.. Enum.GetValues<DayOfWeek>().Select(day => Slot(day, "00:00", 1440))];

    [Fact]
    public void Empty_week_is_one_gap_and_full_week_has_no_issue()
    {
        var gap = Assert.Single(ScheduleRules.Check(ScheduleContent.Empty, _paris));

        Assert.Equal((ScheduleIssueType.Gap, ScheduleRules.WeekMinutes), (gap.Type, gap.DurationMinutes));
        Assert.Empty(ScheduleRules.Check(Content(_music), _paris));
    }

    [Fact]
    public void Gap_from_sunday_night_to_monday_morning_is_one_gap()
    {
        var gap = Assert.Single(ScheduleRules.Check(
            Content(
                [
                    Slot(DayOfWeek.Monday, "06:00", 1080),
                    .. _music.Where(s => s.Day is not (DayOfWeek.Sunday or DayOfWeek.Monday)),
                    Slot(DayOfWeek.Sunday, "00:00", 1320),
                ]),
            _paris));

        Assert.Equal(
            (DayOfWeek.Sunday, new TimeOnly(22, 0), 480), (gap.Day, gap.Time, gap.DurationMinutes));
    }

    [Theory]
    [InlineData(DayOfWeek.Monday, "08:00", 60, DayOfWeek.Monday, "09:00", 60, 0)] // Jointifs.
    [InlineData(DayOfWeek.Monday, "08:00", 90, DayOfWeek.Monday, "09:00", 60, 30)]
    [InlineData(DayOfWeek.Monday, "23:00", 120, DayOfWeek.Tuesday, "00:30", 60, 30)] // Passage de minuit.
    [InlineData(DayOfWeek.Sunday, "23:00", 120, DayOfWeek.Monday, "00:30", 60, 30)] // Fin de semaine.
    public void Overlaps_are_found_across_midnight_and_week_end(
        DayOfWeek day, string time, int duration, DayOfWeek otherDay, string otherTime, int otherDuration, int expected)
    {
        var (first, second) = (Slot(day, time, duration), Slot(otherDay, otherTime, otherDuration));

        var overlaps = ScheduleRules.Check(Content([second, first]), _paris)
            .Where(i => i.Type == ScheduleIssueType.Overlap).ToList();

        Assert.Equal(expected, overlaps.Sum(i => i.DurationMinutes));
        if (expected > 0)
        {
            Assert.Equal(new[] { first.Key, second.Key }.Order(), Assert.Single(overlaps).Keys.Order());
            Assert.Equal(TimeOnly.Parse(otherTime, CultureInfo.InvariantCulture), overlaps[0].Time);
        }
    }

    [Fact]
    public void Exceptions_replace_cancel_and_add()
    {
        var date = new DateOnly(2026, 1, 5); // Lundi.
        var (morning, noon) = (Slot(DayOfWeek.Monday, "08:00", 60), Slot(DayOfWeek.Monday, "12:00", 60));
        var replace = Exception(date, ExceptionAction.Replace, morning.Key, "08:30", 30);
        var cancel = new ExceptionContent(Guid.NewGuid(), date, ExceptionAction.Cancel, noon.Key);
        var add = Exception(date, ExceptionAction.Add, null, "20:00", 120);
        var content = Content([morning, noon], replace, cancel, add);

        Assert.True(ScheduleRules.IsValid(content));
        Assert.Equal([replace.Key, add.Key], ScheduleRules.BlocksOn(content, date).Select(b => b.Key));
        Assert.Equal([morning.Key, noon.Key], ScheduleRules.BlocksOn(content, date.AddDays(7)).Select(b => b.Key));
    }

    [Fact]
    public void Only_what_an_exception_changes_is_reported_on_its_date()
    {
        var date = new DateOnly(2026, 1, 5);
        var late = Slot(DayOfWeek.Monday, "22:00", 180); // Finit mardi à 1h.
        SlotContent[] week =
        [
            Slot(DayOfWeek.Monday, "00:00", 1320), late, Slot(DayOfWeek.Tuesday, "01:00", 1380),
            .. _music.Where(s => s.Day is not (DayOfWeek.Monday or DayOfWeek.Tuesday)),
        ];

        var cancelled = ScheduleRules.Check(
            Content(week, new ExceptionContent(Guid.NewGuid(), date, ExceptionAction.Cancel, late.Key)), _paris);
        var longer = ScheduleRules.Check(
            Content(week, Exception(date, ExceptionAction.Replace, late.Key, "22:00", 240)), _paris);

        Assert.Equal(
            [(date, new TimeOnly(22, 0), 120), (date.AddDays(1), new TimeOnly(0, 0), 60)],
            cancelled.Select(i => (i.Date!.Value, i.Time, i.DurationMinutes)));
        Assert.All(cancelled, i => Assert.Equal(ScheduleIssueType.Gap, i.Type));
        var overlap = Assert.Single(longer);
        Assert.Equal(
            (ScheduleIssueType.Overlap, date.AddDays(1), new TimeOnly(1, 0), 60),
            (overlap.Type, overlap.Date!.Value, overlap.Time, overlap.DurationMinutes));
    }

    [Fact]
    public void Exception_without_its_slot_is_an_orphan_and_changes_nothing()
    {
        var tuesday = new DateOnly(2026, 1, 6);
        var monday = _music.Single(s => s.Day == DayOfWeek.Monday);
        var content = Content(_music, Exception(tuesday, ExceptionAction.Replace, monday.Key, "08:00", 60));

        Assert.Equal(ScheduleIssueType.Orphan, Assert.Single(ScheduleRules.Check(content, _paris)).Type);
        Assert.False(Assert.Single(ScheduleRules.BlocksOn(content, tuesday)).IsException);
    }

    [Fact]
    public void Past_exceptions_are_neither_checked_nor_compared()
    {
        var content = Content(
            _music, Exception(new DateOnly(2025, 12, 1), ExceptionAction.Add, null, "08:00", 60));

        Assert.Empty(ScheduleRules.Check(content, _paris));
        Assert.True(ScheduleRules.Diff(Content(_music), content, _paris.Today).IsEmpty);
    }

    [Fact]
    public void Summer_time_keeps_neighbours_joined_and_skips_the_missing_slot()
    {
        var sunday = new DateOnly(2026, 3, 29);
        SlotContent[] night =
        [
            Slot(DayOfWeek.Sunday, "01:00", 60), Slot(DayOfWeek.Sunday, "02:00", 60), Slot(DayOfWeek.Sunday, "03:00", 60),
        ];

        var airings = ScheduleRules.Airings(Content(night), _paris, sunday, sunday);

        Assert.Equal([night[0].Key, night[2].Key], airings.Select(a => a.Planned.Key));
        Assert.Equal(Utc("2026-03-29T01:00:00Z"), airings[0].EndUtc);
        Assert.Equal(airings[0].EndUtc, airings[1].StartUtc);
        var skipped = Assert.Single(
            ScheduleRules.Check(Content(night), _paris), i => i.Type == ScheduleIssueType.Skipped);
        Assert.Equal((sunday, night[1].Key), (skipped.Date!.Value, Assert.Single(skipped.Keys)));
    }

    [Fact]
    public void Slot_starting_in_the_missing_hour_starts_right_after_it()
    {
        var sunday = new DateOnly(2026, 3, 29);

        var airing = Assert.Single(ScheduleRules.Airings(
            Content([Slot(DayOfWeek.Sunday, "02:30", 60)]), _paris, sunday, sunday));

        Assert.Equal(
            (Utc("2026-03-29T01:00:00Z"), Utc("2026-03-29T01:30:00Z")), (airing.StartUtc, airing.EndUtc));
    }

    [Fact]
    public void Winter_time_gives_the_repeated_hour_to_the_slot_that_covers_it()
    {
        var sunday = new DateOnly(2026, 10, 25);
        SlotContent[] night = [Slot(DayOfWeek.Sunday, "02:00", 60), Slot(DayOfWeek.Sunday, "03:00", 60)];

        var airings = ScheduleRules.Airings(Content(night), _paris, sunday, sunday);

        Assert.Equal(TimeSpan.FromHours(2), airings[0].EndUtc - airings[0].StartUtc);
        Assert.Equal(airings[0].EndUtc, airings[1].StartUtc);
        Assert.Equal(TimeSpan.FromHours(1), airings[1].EndUtc - airings[1].StartUtc);
    }

    [Theory]
    [InlineData("America/Santiago", "2026-09-05", 23)] // Saut à minuit : l'heure manque au dimanche.
    [InlineData("Australia/Lord_Howe", "2026-10-03", 23.5)] // Saut de 30 minutes.
    public void Full_days_stay_joined_in_other_time_zones(string zone, string first, double hours)
    {
        var date = DateOnly.Parse(first, CultureInfo.InvariantCulture);

        var airings = ScheduleRules.Airings(Content(_music), Clock(zone), date, date.AddDays(1));

        Assert.Equal(2, airings.Count);
        Assert.Equal(airings[0].EndUtc, airings[1].StartUtc);
        Assert.Equal(TimeSpan.FromHours(hours), airings[1].EndUtc - airings[1].StartUtc);
    }

    [Fact]
    public void Block_from_the_day_before_is_still_on_air_after_midnight()
    {
        var late = Slot(DayOfWeek.Sunday, "23:00", 120);
        var content = Content([late]);

        Assert.Equal(late.Key, ScheduleRules.BlockAt(content, _paris, Utc("2026-01-04T23:30:00Z"))?.Key);
        Assert.Null(ScheduleRules.BlockAt(content, _paris, Utc("2026-01-05T00:00:00Z")));
        Assert.Equal(late.Key, ScheduleRules.SlotAt(content, 30)?.Key);
        Assert.Null(ScheduleRules.SlotAt(content, 60));
    }

    [Fact]
    public void Diff_lists_added_changed_and_removed_slots()
    {
        var (kept, moved, removed, added) = (
            Slot(DayOfWeek.Monday, "08:00", 60), Slot(DayOfWeek.Monday, "10:00", 60),
            Slot(DayOfWeek.Monday, "12:00", 60), Slot(DayOfWeek.Monday, "14:00", 60));
        var later = moved with { Time = new TimeOnly(10, 30) };

        var diff = ScheduleRules.Diff(
            Content([kept, moved, removed]), Content([kept, later, added]), _paris.Today);

        Assert.Equal([new(removed, null), new(moved, later), new(null, added)], diff.Slots);
        Assert.Empty(diff.Exceptions);
    }

    [Fact]
    public void Invalid_content_is_refused()
    {
        var slot = Slot(DayOfWeek.Monday, "08:00", 60);
        var date = new DateOnly(2026, 1, 5);
        ScheduleContent[] refused =
        [
            Content([slot, slot]),
            Content([slot with { Time = new TimeOnly(8, 2) }]),
            Content([slot with { DurationMinutes = 0 }]),
            Content([slot with { DurationMinutes = 1445 }]),
            Content([slot with { Kind = "jingle" }]),
            Content([slot with { Kind = ScheduleKind.Live, ShowId = null }]),
            Content([slot], Exception(date, ExceptionAction.Add, slot.Key, "08:00", 60)),
            Content([slot], Exception(date, ExceptionAction.Replace, null, "08:00", 60)),
            Content([slot], Exception(date, ExceptionAction.Cancel, slot.Key, "08:00", 60)),
            Content([slot], new ExceptionContent(Guid.NewGuid(), date, ExceptionAction.Add)),
            Content(
                [slot],
                new ExceptionContent(Guid.NewGuid(), date, ExceptionAction.Cancel, slot.Key),
                new ExceptionContent(Guid.NewGuid(), date, ExceptionAction.Cancel, slot.Key)),
        ];

        Assert.True(ScheduleRules.IsValid(Content([slot])));
        Assert.All(refused, content => Assert.False(ScheduleRules.IsValid(content)));
    }

    private static ScheduleContent Content(SlotContent[] slots, params ExceptionContent[] exceptions) =>
        new(slots, exceptions);

    private static SlotContent Slot(DayOfWeek day, string time, int duration) => new(
        Guid.NewGuid(), day, TimeOnly.Parse(time, CultureInfo.InvariantCulture), duration, ScheduleKind.Live, _show);

    private static ExceptionContent Exception(
        DateOnly date, string action, Guid? slot, string time, int duration) => new(
        Guid.NewGuid(), date, action, slot, TimeOnly.Parse(time, CultureInfo.InvariantCulture), duration,
        ScheduleKind.Live, _show);
}
