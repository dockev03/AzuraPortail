using AzuraPortail.Core;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Ads;
using AzuraPortail.Infrastructure.Archive;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Notifications;
using AzuraPortail.Infrastructure.Planning;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests;

public sealed class PeriodicJobTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Interval_slot_is_the_last_round_time()
    {
        var job = PeriodicJob.Every("t", TimeSpan.FromSeconds(30));

        Assert.Equal(Utc(2026, 6, 10, 12, 0, 30), job.LatestSlot(Utc(2026, 6, 10, 12, 0, 59), null));
    }

    [Fact]
    public void Daily_slot_follows_the_station_time_and_waits_for_it()
    {
        var paris = StationClock.TryCreate("Europe/Paris", TimeProvider.System);
        var job = PeriodicJob.Daily("t", new TimeOnly(3, 40));

        Assert.Equal(Utc(2026, 6, 10, 1, 40, 0), job.LatestSlot(Utc(2026, 6, 10, 1, 40, 0), paris));
        Assert.Equal(Utc(2026, 6, 9, 1, 40, 0), job.LatestSlot(Utc(2026, 6, 10, 1, 39, 59), paris));
        Assert.Equal(Utc(2026, 1, 10, 2, 40, 0), job.LatestSlot(Utc(2026, 1, 10, 12, 0, 0), paris));
        Assert.Null(job.LatestSlot(Utc(2026, 6, 10, 1, 40, 0), null));
    }

    [Fact]
    public async Task Two_workers_queue_a_slot_once_and_wait_for_the_previous_one()
    {
        await using var host = await JobTestHost.StartAsync();
        Task<bool> Enqueue(DateTimeOffset slot) => host.WithQueueAsync(
            queue => queue.EnqueuePeriodicAsync(JobTestHost.TestType, slot, 1, null, Token));

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Enqueue(host.Time.Now)));
        Assert.Single(results, queued => queued);

        Assert.False(await Enqueue(host.Time.Now.AddSeconds(30)));
        await host.Runner.RunNextAsync(Token);
        Assert.False(await Enqueue(host.Time.Now));
        Assert.True(await Enqueue(host.Time.Now.AddSeconds(30)));
    }

    [Fact]
    public async Task Nightly_purge_waits_for_a_station_then_deletes_old_finished_jobs_only()
    {
        await using var host = await JobTestHost.StartAsync();
        await host.EnqueueAsync("old");
        await host.Runner.RunNextAsync(Token);
        host.Time.Now += TimeSpan.FromDays(8);
        await host.EnqueueAsync("recent");
        await host.Runner.RunNextAsync(Token);
        await host.EnqueueAsync("waiting", runAt: host.Time.Now.AddDays(1));

        await host.ScheduleAsync();
        Assert.Equal(3, (await host.JobsAsync()).Count);

        await AddStationAsync(host, "Europe/Paris");
        await host.ScheduleAsync();
        await host.ScheduleAsync();
        await host.Runner.RunNextAsync(Token);

        var jobs = await host.JobsAsync();
        Assert.Equal(
            [
                "recent",
                "waiting",
                $"{PlaceAds.Type}@20260618T020500Z",
                $"{PurgeFinishedJobs.Type}@20260618T014000Z",
                $"{PurgeAuditLog.Type}@20260618T015000Z",
                $"{PurgeArchive.Type}@20260618T020500Z",
                $"{PurgeExpiredAccess.Type}@20260618T014500Z",
                $"{PurgePlanning.Type}@20260618T020000Z",
                $"{AudioMaintenance.Type}@20260618T015500Z",
                $"{SendDigests.Type}@20260618T050000Z",
            ],
            jobs.Select(j => j.DedupKey!).OrderBy(key => key.Length));
        Assert.All(jobs.Where(j => j.Type == PurgeFinishedJobs.Type), j =>
        {
            Assert.Equal(JobStatus.Done, j.Status);
            Assert.NotNull(j.StationId);
        });
    }

    [Fact]
    public async Task Unknown_time_zone_does_not_stop_the_scheduler()
    {
        await using var host = await JobTestHost.StartAsync();
        await AddStationAsync(host, "Europe/Nulle-Part");

        await host.ScheduleAsync();

        Assert.Empty(await host.JobsAsync());
    }

    private static Task AddStationAsync(JobTestHost host, string timeZone) => host.WithDbAsync(async db =>
    {
        db.Stations.Add(new Station { Name = "Test", TimeZone = timeZone, Language = "fr" });
        await db.SaveChangesAsync(Token);
    });

    private static DateTimeOffset Utc(int year, int month, int day, int hour, int minute, int second) =>
        new(year, month, day, hour, minute, second, TimeSpan.Zero);
}
