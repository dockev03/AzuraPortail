using System.Globalization;
using AzuraPortail.Core.Time;
using Xunit;

namespace AzuraPortail.Core.Tests.Time;

public sealed class StationClockTests
{
    [Theory]
    // Heures ordinaires, hiver puis été.
    [InlineData("Europe/Paris", "2026-01-15T08:00", "2026-01-15T07:00:00Z", LocalTimeAdjustment.None)]
    [InlineData("Europe/Paris", "2026-07-15T08:00", "2026-07-15T06:00:00Z", LocalTimeAdjustment.None)]
    // Heure d'été : 2h-3h n'existe pas, tout va à 3h00.
    [InlineData("Europe/Paris", "2026-03-29T01:59", "2026-03-29T00:59:00Z", LocalTimeAdjustment.None)]
    [InlineData("Europe/Paris", "2026-03-29T02:00", "2026-03-29T01:00:00Z", LocalTimeAdjustment.ShiftedAfterGap)]
    [InlineData("Europe/Paris", "2026-03-29T02:30", "2026-03-29T01:00:00Z", LocalTimeAdjustment.ShiftedAfterGap)]
    [InlineData("Europe/Paris", "2026-03-29T03:00", "2026-03-29T01:00:00Z", LocalTimeAdjustment.None)]
    // Heure d'hiver : 2h-3h existe deux fois, la première est retenue.
    [InlineData("Europe/Paris", "2026-10-25T01:59", "2026-10-24T23:59:00Z", LocalTimeAdjustment.None)]
    [InlineData("Europe/Paris", "2026-10-25T02:00", "2026-10-25T00:00:00Z", LocalTimeAdjustment.FirstOfRepeated)]
    [InlineData("Europe/Paris", "2026-10-25T02:30", "2026-10-25T00:30:00Z", LocalTimeAdjustment.FirstOfRepeated)]
    [InlineData("Europe/Paris", "2026-10-25T03:00", "2026-10-25T02:00:00Z", LocalTimeAdjustment.None)]
    // Décalage négatif.
    [InlineData("America/New_York", "2026-03-08T02:30", "2026-03-08T07:00:00Z", LocalTimeAdjustment.ShiftedAfterGap)]
    [InlineData("America/New_York", "2026-11-01T01:30", "2026-11-01T05:30:00Z", LocalTimeAdjustment.FirstOfRepeated)]
    // Saut de 30 minutes seulement.
    [InlineData("Australia/Lord_Howe", "2026-10-04T02:15", "2026-10-03T15:30:00Z", LocalTimeAdjustment.ShiftedAfterGap)]
    [InlineData("Australia/Lord_Howe", "2026-10-04T02:30", "2026-10-03T15:30:00Z", LocalTimeAdjustment.None)]
    // Saut à minuit.
    [InlineData("America/Santiago", "2026-09-06T00:30", "2026-09-06T04:00:00Z", LocalTimeAdjustment.ShiftedAfterGap)]
    // Jamais de changement d'heure.
    [InlineData("Indian/Reunion", "2026-03-29T02:30", "2026-03-28T22:30:00Z", LocalTimeAdjustment.None)]
    [InlineData("UTC", "2026-03-29T02:30", "2026-03-29T02:30:00Z", LocalTimeAdjustment.None)]
    public void Local_time_becomes_an_instant(string zone, string local, string utc, LocalTimeAdjustment adjustment)
    {
        var requested = DateTime.Parse(local, CultureInfo.InvariantCulture);

        var resolved = Clock(zone).Resolve(DateOnly.FromDateTime(requested), TimeOnly.FromDateTime(requested));

        Assert.Equal(new ResolvedTime(Utc(utc), adjustment), resolved);
        Assert.Equal(TimeSpan.Zero, resolved.Utc.Offset);
    }

    [Theory]
    [InlineData("Europe/Paris", "2026-03-28", 24)]
    [InlineData("Europe/Paris", "2026-03-29", 23)]
    [InlineData("Europe/Paris", "2026-10-25", 25)]
    [InlineData("America/Santiago", "2026-09-06", 23)]
    public void Broadcast_day_follows_the_real_length(string zone, string date, int hours)
    {
        var clock = Clock(zone);
        var day = clock.DayOf(DateOnly.Parse(date, CultureInfo.InvariantCulture));

        Assert.Equal(TimeSpan.FromHours(hours), day.EndUtc - day.StartUtc);
        Assert.Equal(day.Date, clock.DateOf(day.StartUtc));
        Assert.Equal(day.Date, clock.DateOf(day.EndUtc.AddTicks(-1)));
        Assert.Equal(day.Date.AddDays(1), clock.DateOf(day.EndUtc));
    }

    [Fact]
    public void Today_is_the_date_at_the_station_not_in_utc()
    {
        var clock = Clock("Europe/Paris", "2026-07-14T22:30:00Z");

        Assert.Equal(new DateOnly(2026, 7, 15), clock.Today);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Europe/Nulle-Part")]
    [InlineData("Romance Standard Time")]
    public void Only_known_iana_zones_are_accepted(string zone) =>
        Assert.Null(StationClock.TryCreate(zone, TimeProvider.System));

    internal static StationClock Clock(string zone, string now = "2026-01-01T00:00:00Z") =>
        StationClock.TryCreate(zone, new FixedTime(Utc(now))) ?? throw new InvalidOperationException(zone);

    internal static DateTimeOffset Utc(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture);

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
