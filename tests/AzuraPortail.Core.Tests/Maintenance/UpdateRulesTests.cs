using AzuraPortail.Core.Maintenance;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Core.Time;
using Xunit;

namespace AzuraPortail.Core.Tests.Maintenance;

public sealed class UpdateRulesTests
{
    private static readonly StationClock _paris = StationClock.TryCreate("Europe/Paris", TimeProvider.System)!;

    private static readonly DateTimeOffset _noon = new(2026, 6, 17, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Nothing_live_nor_planned_allows_the_update() =>
        Assert.Equal(UpdateVerdict.Allowed, Judge(_noon));

    [Fact]
    public void Any_single_sign_of_a_live_refuses()
    {
        Assert.Equal(UpdateVerdict.Live, Judge(_noon, azuraCast: true));
        Assert.Equal(UpdateVerdict.Live, Judge(_noon, session: true));
        Assert.Equal(UpdateVerdict.Live, Judge(_noon, signal: Signal(live: true, seconds: 44)));

        // Le studio se dit en direct alors qu'AzuraCast ne répond pas.
        Assert.Equal(UpdateVerdict.Live, Judge(_noon, azuraCast: null, signal: Signal(live: true, seconds: 1)));
    }

    [Fact]
    public void Old_or_quiet_signal_does_not_refuse()
    {
        Assert.Equal(UpdateVerdict.Allowed, Judge(_noon, signal: Signal(live: true, seconds: 45)));
        Assert.Equal(UpdateVerdict.Allowed, Judge(_noon, signal: Signal(live: false, seconds: 1)));
    }

    [Fact]
    public void Silent_azuracast_is_never_taken_as_no_live() =>
        Assert.Equal(UpdateVerdict.Unknown, Judge(_noon, azuraCast: null));

    [Theory]
    [InlineData("13:49:59", UpdateVerdict.Allowed)]
    [InlineData("13:50:00", UpdateVerdict.LivePlanned)]
    [InlineData("14:59:59", UpdateVerdict.LivePlanned)]
    [InlineData("15:00:00", UpdateVerdict.Allowed)]
    public void Planned_live_refuses_from_ten_minutes_before_to_its_end(string local, UpdateVerdict expected)
    {
        var live = Slot(DayOfWeek.Wednesday, "14:00", 60);
        var time = TimeSpan.Parse(local, System.Globalization.CultureInfo.InvariantCulture);

        // Même heure de la station avant et après le passage à l'heure d'hiver du 25 octobre 2026.
        var summer = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.FromHours(2)) + time;
        var winter = new DateTimeOffset(2026, 10, 28, 0, 0, 0, TimeSpan.FromHours(1)) + time;
        Assert.Equal(expected, Judge(summer, slot: live));
        Assert.Equal(expected, Judge(winter, slot: live));
    }

    [Theory]
    [InlineData(2026, 3, 29, 0, 49, UpdateVerdict.Allowed)] // 1h49, avant le saut de 2h à 3h.
    [InlineData(2026, 3, 29, 0, 50, UpdateVerdict.LivePlanned)] // 3h00 arrive dix minutes après 1h50.
    [InlineData(2026, 10, 25, 1, 49, UpdateVerdict.Allowed)] // 2h49, la seconde fois.
    [InlineData(2026, 10, 25, 1, 50, UpdateVerdict.LivePlanned)]
    public void Margin_is_real_time_on_the_night_the_clocks_change(
        int year, int month, int day, int utcHour, int utcMinute, UpdateVerdict expected) =>
        Assert.Equal(expected, Judge(
            new(year, month, day, utcHour, utcMinute, 0, TimeSpan.Zero), slot: Slot(DayOfWeek.Sunday, "03:00", 60)));

    [Fact]
    public void Live_just_after_or_across_midnight_counts()
    {
        var after = Slot(DayOfWeek.Thursday, "00:05", 60);
        Assert.Equal(UpdateVerdict.LivePlanned, Judge(new(2026, 6, 17, 21, 56, 0, TimeSpan.Zero), slot: after));
        var across = Slot(DayOfWeek.Wednesday, "23:00", 120);
        Assert.Equal(UpdateVerdict.LivePlanned, Judge(new(2026, 6, 17, 22, 30, 0, TimeSpan.Zero), slot: across));
    }

    [Fact]
    public void Recorded_show_does_not_refuse() => Assert.Equal(
        UpdateVerdict.Allowed, Judge(_noon, slot: Slot(DayOfWeek.Wednesday, "14:00", 60, ScheduleKind.Recorded)));

    private static UpdateVerdict Judge(
        DateTimeOffset now, bool? azuraCast = false, bool session = false, LiveSignal? signal = null,
        SlotContent? slot = null) =>
        UpdateRules.Judge(
            azuraCast, session, signal is null ? [] : [signal], slot is null ? null : new([slot], []), _paris, now);

    private static LiveSignal Signal(bool live, int seconds) =>
        new() { StationId = Guid.Empty, Source = LiveSource.Studio, Live = live, ReceivedAt = _noon.AddSeconds(-seconds) };

    private static SlotContent Slot(DayOfWeek day, string time, int minutes, string kind = ScheduleKind.Live) =>
        new(Guid.NewGuid(), day, TimeOnly.Parse(time, System.Globalization.CultureInfo.InvariantCulture), minutes,
            kind, null, null);
}
