using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Notifications;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests.Notifications;

public sealed class DigestScheduleTests
{
    // 7 h à Paris : 6 h UTC en hiver, 5 h UTC en été, y compris les jours de changement.
    [Theory]
    [InlineData(3, 28, 6)]
    [InlineData(3, 29, 5)]
    [InlineData(10, 24, 5)]
    [InlineData(10, 25, 6)]
    public void Digest_follows_station_time_across_clock_changes(int month, int day, int utcHour)
    {
        var clock = StationClock.TryCreate("Europe/Paris", TimeProvider.System)!;
        var job = PeriodicJob.Daily(SendDigests.Type, SendDigests.Time);
        var noon = new DateTimeOffset(2026, month, day, 12, 0, 0, TimeSpan.Zero);

        Assert.Equal(
            new DateTimeOffset(2026, month, day, utcHour, 0, 0, TimeSpan.Zero),
            job.LatestSlot(noon, clock));
    }
}
