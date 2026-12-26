using AzuraPortail.Core.Playout;
using Xunit;
using static AzuraPortail.Core.Tests.Time.StationClockTests;

namespace AzuraPortail.Core.Tests.Playout;

public sealed class VoiceTrackTests
{
    [Fact]
    public void Recurrence_respects_station_time_and_inclusive_validity()
    {
        var voice = Voice(new DateOnly(2026, 3, 23), new DateOnly(2026, 3, 30), [DayOfWeek.Monday]);

        var occurrences = voice.Occurrences(Clock("Europe/Paris"),
            Utc("2026-03-22T00:00:00Z"), Utc("2026-04-08T00:00:00Z"));

        Assert.Equal([Utc("2026-03-23T07:00:00Z"), Utc("2026-03-30T06:00:00Z")], occurrences);
    }

    [Fact]
    public void One_off_does_not_repeat_or_reappear_after_its_due_time()
    {
        var voice = Voice(new DateOnly(2026, 10, 25), new DateOnly(2026, 11, 1), []);

        var clock = Clock("Europe/Paris");
        Assert.Equal(Utc("2026-10-25T07:00:00Z"), Assert.Single(
            voice.Occurrences(clock, Utc("2026-10-24T00:00:00Z"), Utc("2026-11-02T00:00:00Z"))));
        Assert.Empty(voice.Occurrences(clock, Utc("2026-10-25T07:00:01Z"), Utc("2026-11-02T00:00:00Z")));
    }

    private static VoiceTrack Voice(DateOnly date, DateOnly validTo, DayOfWeek[] days) => new()
    {
        StationId = Guid.NewGuid(),
        ShowId = Guid.NewGuid(),
        AudioAssetId = Guid.NewGuid(),
        AudioVersionId = Guid.NewGuid(),
        Title = "Intervention",
        Date = date,
        Time = new TimeOnly(8, 0),
        ValidTo = validTo,
        Days = days,
    };
}
