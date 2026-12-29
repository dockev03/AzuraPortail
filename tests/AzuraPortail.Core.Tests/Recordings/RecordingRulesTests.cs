using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Recordings;
using AzuraPortail.Core.Time;
using Xunit;

namespace AzuraPortail.Core.Tests.Recordings;

public sealed class RecordingRulesTests
{
    private static readonly DateTimeOffset _start = new(2026, 6, 17, 5, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_show_freezes_one_hour_before_its_slot()
    {
        Assert.False(RecordingRules.IsFrozen(_start, _start.AddHours(-1).AddSeconds(-1)));
        Assert.True(RecordingRules.IsFrozen(_start, _start.AddHours(-1)));
    }

    [Theory]
    // Nuit du 28 au 29 mars 2026 : de 2 h on passe à 3 h. 3 h 30 locale tombe à 01:30 UTC, le gel à 00:30 UTC.
    [InlineData(2026, 3, 29, 3, 30, "2026-03-29T00:30:00Z")]
    // Nuit du 24 au 25 octobre 2026 : 3 h redevient 2 h. 3 h 30 locale tombe à 02:30 UTC, le gel à 01:30 UTC.
    [InlineData(2026, 10, 25, 3, 30, "2026-10-25T01:30:00Z")]
    public void The_freeze_counts_real_hours_across_clock_changes(
        int year, int month, int day, int hour, int minute, string expected)
    {
        var clock = StationClock.TryCreate("Europe/Paris", TimeProvider.System)!;
        var start = clock.Resolve(new DateOnly(year, month, day), new TimeOnly(hour, minute)).Utc;

        Assert.Equal(DateTimeOffset.Parse(expected, System.Globalization.CultureInfo.InvariantCulture),
            RecordingRules.FrozenAt(start));
    }

    [Theory]
    [InlineData(-25, false, false)]
    [InlineData(-24, true, false)]
    [InlineData(-3, true, true)]
    [InlineData(0, false, false)]
    public void Authors_are_warned_before_managers(int hours, bool authors, bool managers) =>
        Assert.Equal((authors, managers), RecordingRules.AlertsDue(_start, _start.AddHours(hours)));

    [Theory]
    [InlineData(new string?[0], "uploading")]
    [InlineData(new string?[] { "ready", null }, "uploading")]
    [InlineData(new string?[] { "ready", "processing" }, "analyzing")]
    [InlineData(new string?[] { null, "rejected" }, "rejected")]
    [InlineData(new string?[] { "ready", "ready" }, "ready")]
    public void Status_follows_the_parts(string?[] parts, string expected) =>
        Assert.Equal(expected, RecordingRules.Status(parts));

    [Theory]
    [InlineData(3_600_000, 0, null)]
    [InlineData(3_600_000, 1, "too_long_for_slot")]
    [InlineData(3_240_000, 0, null)]
    [InlineData(3_239_999, 0, "too_short_for_slot")]
    public void Duration_counts_the_ad_screens(long parts, long screens, string? expected) =>
        Assert.Equal(expected, RecordingRules.Duration(parts, screens, TimeSpan.FromHours(1)));

    [Theory]
    [InlineData(AudioOrigin.Upload, 1200, 0)]
    [InlineData(AudioOrigin.Correction, 1200, 1000)]
    [InlineData(AudioOrigin.Correction, 250, 0)]
    [InlineData(AudioOrigin.Correction, null, 0)]
    public void Track_times_follow_the_trimmed_silence(string origin, int? silence, int expected) =>
        Assert.Equal(expected, RecordingRules.TrimmedStartMs(origin, silence));
}
