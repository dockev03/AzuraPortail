using AzuraPortail.Core.Planning;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Core.Time;
using Xunit;

namespace AzuraPortail.Core.Tests.Planning;

/// <summary>Règles du planning et de la réservation. Paris : été le 29 mars 2026, hiver le 25 octobre 2026.</summary>
public sealed class PlanningRulesTests
{
    private static readonly Guid _show = Guid.NewGuid();

    private sealed class Fixed(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static StationClock Clock(DateTimeOffset now) => StationClock.TryCreate("Europe/Paris", new Fixed(now))!;

    private static DateTimeOffset Utc(int month, int day, int hour, int minute = 0) =>
        new(2026, month, day, hour, minute, 0, TimeSpan.Zero);

    private static SlotContent Slot(DayOfWeek day, int hour, int minutes, string kind = ScheduleKind.Live) =>
        new(Guid.NewGuid(), day, new(hour, 0), minutes, kind, _show);

    [Fact]
    public void Shifts_keep_live_and_recorded_shows_only()
    {
        var music = Slot(DayOfWeek.Wednesday, 10, 60, ScheduleKind.Music);
        var content = new ScheduleContent(
            [Slot(DayOfWeek.Wednesday, 7, 60), Slot(DayOfWeek.Wednesday, 8, 60, ScheduleKind.Recorded), music], []);

        var shifts = PlanningRules.Shifts(content, Clock(Utc(6, 1, 0)), new(2026, 6, 10), new(2026, 6, 10));

        Assert.Equal([ScheduleKind.Live, ScheduleKind.Recorded], shifts.Select(s => s.Kind));
        Assert.Equal(Utc(6, 10, 5), shifts[0].StartUtc);
    }

    [Fact]
    public void Shift_replaced_for_a_date_keeps_the_key_of_the_weekly_slot()
    {
        var slot = Slot(DayOfWeek.Wednesday, 7, 60);
        var content = new ScheduleContent([slot], [new(
            Guid.NewGuid(), new(2026, 6, 10), ExceptionAction.Replace, slot.Key, new(9, 0), 60, ScheduleKind.Live,
            _show)]);

        var shift = Assert.Single(
            PlanningRules.Shifts(content, Clock(Utc(6, 1, 0)), new(2026, 6, 10), new(2026, 6, 10)));

        Assert.Equal((slot.Key, new TimeOnly(9, 0)), (shift.SlotKey, shift.Time));
    }

    [Fact]
    public void Booking_across_the_spring_change_lasts_one_hour_less()
    {
        var clock = Clock(Utc(3, 20, 0));

        var booking = PlanningRules.Booking(clock, new(2026, 3, 29), new(1, 0), new(4, 0))!.Value;

        Assert.Equal((Utc(3, 29, 0), Utc(3, 29, 2)), booking);
    }

    [Fact]
    public void Booking_entirely_inside_the_skipped_hour_is_refused() =>
        Assert.Null(PlanningRules.Booking(Clock(Utc(3, 20, 0)), new(2026, 3, 29), new(2, 0), new(3, 0)));

    [Fact]
    public void Booking_over_the_repeated_hour_takes_the_first_one_and_counts_the_real_duration()
    {
        var clock = Clock(Utc(10, 20, 0));

        var booking = PlanningRules.Booking(clock, new(2026, 10, 25), new(2, 0), new(4, 0))!.Value;

        Assert.Equal((Utc(10, 25, 0), Utc(10, 25, 3)), booking);

        // 4 h à la montre, 5 h réelles : trop long.
        Assert.Null(PlanningRules.Booking(clock, new(2026, 10, 25), new(1, 0), new(5, 0)));
    }

    [Theory]
    [InlineData("2026-06-10", "14:00", "15:00", true)]
    [InlineData("2026-06-10", "23:00", "01:00", true)] // finit le lendemain
    [InlineData("2026-06-10", "14:00", "18:00", true)]
    [InlineData("2026-06-10", "14:00", "18:15", false)] // plus de 4 h
    [InlineData("2026-06-10", "14:10", "15:00", false)] // hors pas
    [InlineData("2026-06-10", "14:00", "14:00", false)]
    [InlineData("2026-06-10", "08:00", "09:00", false)] // déjà passé
    [InlineData("2026-06-09", "14:00", "15:00", false)]
    [InlineData("2026-08-09", "14:00", "15:00", true)] // 60e jour
    [InlineData("2026-08-10", "14:00", "15:00", false)]
    public void Booking_limits(string date, string from, string to, bool accepted) =>
        Assert.Equal(accepted, PlanningRules.Booking(
            Clock(Utc(6, 10, 8)), DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture),
            TimeOnly.Parse(from, System.Globalization.CultureInfo.InvariantCulture),
            TimeOnly.Parse(to, System.Globalization.CultureInfo.InvariantCulture)) is not null);

    [Theory]
    [InlineData(ScheduleKind.Live, 7, true)]
    [InlineData(ScheduleKind.Live, 9, false)] // bout à bout
    [InlineData(ScheduleKind.Recorded, 7, false)]
    public void Only_a_live_show_takes_the_studio(string kind, int hour, bool expected)
    {
        var content = new ScheduleContent([Slot(DayOfWeek.Wednesday, 7, 120, kind)], []);
        var start = Utc(6, 10, hour - 2);

        Assert.Equal(expected, PlanningRules.FallsOnLive(content, Clock(Utc(6, 1, 0)), start, start.AddHours(1)));
    }

    [Fact]
    public void Reminder_waits_for_the_lead_and_for_a_day_after_the_request()
    {
        var start = Utc(6, 20, 7);

        Assert.False(PlanningRules.IsReminderDue(Utc(6, 1, 0), start, start.AddHours(-73)));
        Assert.True(PlanningRules.IsReminderDue(Utc(6, 1, 0), start, start.AddHours(-72)));
        Assert.False(PlanningRules.IsReminderDue(start.AddHours(-20), start, start.AddHours(-10)));
        Assert.False(PlanningRules.IsReminderDue(Utc(6, 1, 0), start, start));
    }

    [Fact]
    public void Availability_covers_a_whole_shift_of_a_declared_day()
    {
        var evening = new Availability
        {
            StationId = Guid.Empty,
            UserId = Guid.Empty,
            Days = 1 << (int)DayOfWeek.Wednesday,
            From = new(18, 0),
            To = default,
        };
        var wednesday = new DateOnly(2026, 6, 10);

        Assert.True(PlanningRules.Covers(evening, wednesday, new(22, 0), 120));
        Assert.False(PlanningRules.Covers(evening, wednesday, new(23, 0), 120));
        Assert.False(PlanningRules.Covers(evening, wednesday, new(17, 0), 120));
        Assert.False(PlanningRules.Covers(evening, wednesday.AddDays(1), new(19, 0), 60));
    }

    [Fact]
    public void Calendar_escapes_text_folds_long_lines_and_keeps_whole_days()
    {
        var text = ICalendar.Write(
            "Radio; a, b",
            [
                new("1@x", "Studio : essai\nBEGIN:VEVENT " + new string('é', 80), Utc(6, 10, 5), Utc(6, 10, 7)),
                new("2@x", "Absence", Utc(6, 10, 0), Utc(6, 12, 0), AllDay: true),
            ],
            Utc(6, 1, 0));

        var lines = text.Split("\r\n");
        Assert.Contains("X-WR-CALNAME:Radio\\; a\\, b", lines);
        Assert.Contains("DTSTART:20260610T050000Z", lines);
        Assert.Contains("DTSTART;VALUE=DATE:20260610", lines);
        Assert.Contains("DTEND;VALUE=DATE:20260613", lines);
        Assert.Equal(2, lines.Count(l => l == "BEGIN:VEVENT"));
        Assert.All(lines, line => Assert.True(System.Text.Encoding.UTF8.GetByteCount(line) <= 75));
        Assert.Contains("essai\\nBEGIN:VEVENT", text.Replace("\r\n ", "", StringComparison.Ordinal));
    }
}
