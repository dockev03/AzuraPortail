using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Time;
using Xunit;

namespace AzuraPortail.Core.Tests.Ads;

public sealed class CampaignRulesTests
{
    private static readonly DateOnly _start = new(2027, 3, 1);
    private static readonly DateOnly _end = new(2027, 3, 28);

    [Theory]
    [InlineData("draft", "2027-03-10", "draft")]
    [InlineData("approved", "2027-02-28", "approved")]
    [InlineData("approved", "2027-03-01", "running")]
    [InlineData("approved", "2027-03-28", "running")]
    [InlineData("approved", "2027-03-29", "ended")]
    [InlineData("paused", "2027-03-10", "paused")]
    [InlineData("paused", "2027-03-29", "ended")]
    [InlineData("cancelled", "2027-03-29", "cancelled")]
    public void Phase_is_read_from_the_dates(string status, string today, string expected) =>
        Assert.Equal(expected, CampaignRules.PhaseOf(status, _start, _end, DateOnly.Parse(today)));

    // Le 28 mars 2027 finit à 22h UTC (heure d'été) : « terminée » suit la date de la station.
    [Theory]
    [InlineData("2027-03-28T21:59:00Z", "running")]
    [InlineData("2027-03-28T22:00:00Z", "ended")]
    public void Last_day_ends_at_station_midnight_across_the_time_change(string now, string expected)
    {
        var clock = StationClock.TryCreate("Europe/Paris", new FixedTime(DateTimeOffset.Parse(now)))!;

        Assert.Equal(expected, CampaignRules.PhaseOf("approved", _start, _end, clock.Today));
    }

    [Theory]
    [InlineData(1, "07:00", "09:00", 1, true)]
    [InlineData(127, "18:00", "00:00", 100, true)]
    [InlineData(0, "07:00", "09:00", 1, false)]
    [InlineData(128, "07:00", "09:00", 1, false)]
    [InlineData(1, "09:00", "07:00", 1, false)]
    [InlineData(1, "07:00", "07:00", 1, false)]
    [InlineData(1, "07:00:30", "09:00", 1, false)]
    [InlineData(1, "07:00", "09:00", 0, false)]
    public void Windows_stay_within_one_day(int days, string start, string end, int weight, bool valid) =>
        Assert.Equal(valid, CampaignRules.IsValidWindow(days, TimeOnly.Parse(start), TimeOnly.Parse(end), weight));

    [Fact]
    public void Period_is_ordered_and_bounded()
    {
        Assert.True(CampaignRules.IsValidPeriod(_start, _start));
        Assert.False(CampaignRules.IsValidPeriod(_end, _start));
        Assert.False(CampaignRules.IsValidPeriod(_start, _start.AddDays(CampaignRules.MaxDays)));
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
