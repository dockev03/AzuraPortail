using AzuraPortail.Infrastructure.Jobs;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests;

public sealed class JobQueueTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Concurrent_workers_never_take_the_same_job()
    {
        await using var host = await JobTestHost.StartAsync();
        for (var i = 0; i < 20; i++)
        {
            await host.EnqueueAsync();
        }

        var claimed = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            List<Guid> ids = [];
            while (await host.ClaimAsync() is { } job)
            {
                ids.Add(job.Id);
            }

            return ids;
        }));

        var all = claimed.SelectMany(ids => ids).ToList();
        Assert.Equal(20, all.Count);
        Assert.Equal(20, all.Distinct().Count());
    }

    [Fact]
    public async Task Job_waits_for_its_time()
    {
        await using var host = await JobTestHost.StartAsync();
        await host.EnqueueAsync(runAt: host.Time.Now.AddMinutes(1));

        Assert.Null(await host.ClaimAsync());

        host.Time.Now += TimeSpan.FromMinutes(1);
        Assert.NotNull(await host.ClaimAsync());
    }

    [Fact]
    public async Task Job_of_a_dead_worker_is_taken_again_and_the_old_one_cannot_close_it()
    {
        await using var host = await JobTestHost.StartAsync();
        await host.EnqueueAsync();
        var first = await host.ClaimAsync();
        Assert.Null(await host.ClaimAsync());

        host.Time.Now += new JobOptions().LeaseDuration;
        var second = await host.ClaimAsync();

        Assert.Equal(first!.Id, second!.Id);
        Assert.Equal(2, second.Attempts);
        Assert.False(await host.WithQueueAsync(queue => queue.CompleteAsync(first, Token)));
        Assert.False(await host.WithQueueAsync(queue => queue.RenewAsync(first, Token)));
        Assert.True(await host.WithQueueAsync(queue => queue.CompleteAsync(second, Token)));
    }

    [Fact]
    public async Task Renewed_lease_keeps_the_job()
    {
        await using var host = await JobTestHost.StartAsync();
        await host.EnqueueAsync();
        var job = await host.ClaimAsync();

        host.Time.Now += TimeSpan.FromSeconds(50);
        Assert.True(await host.WithQueueAsync(queue => queue.RenewAsync(job!, Token)));
        host.Time.Now += TimeSpan.FromSeconds(50);

        Assert.Null(await host.ClaimAsync());
    }

    [Fact]
    public async Task Job_lost_on_its_last_attempt_ends_as_failed()
    {
        await using var host = await JobTestHost.StartAsync();
        await host.EnqueueAsync(maxAttempts: 1);
        await host.ClaimAsync();
        host.Time.Now += new JobOptions().LeaseDuration;

        Assert.Null(await host.ClaimAsync());
        await host.ScheduleAsync();

        Assert.Equal(JobStatus.Failed, Assert.Single(await host.JobsAsync()).Status);
    }

    [Fact]
    public async Task Same_key_is_queued_once_even_after_completion()
    {
        await using var host = await JobTestHost.StartAsync();

        Assert.True(await host.EnqueueAsync("plan:42"));
        Assert.False(await host.EnqueueAsync("plan:42"));
        await host.Runner.RunNextAsync(Token);
        Assert.False(await host.EnqueueAsync("plan:42"));

        Assert.Single(await host.JobsAsync());
    }

    [Fact]
    public async Task Job_is_dropped_with_the_transaction_that_queued_it()
    {
        await using var host = await JobTestHost.StartAsync();

        await host.WithDbAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(Token);
            var queue = new JobQueue(db, host.Time, new JobOptions());
            Assert.True(await queue.EnqueueAsync(JobTestHost.TestType, 1, cancellationToken: Token));
            await transaction.RollbackAsync(Token);
        });

        Assert.Empty(await host.JobsAsync());
    }

    [Theory]
    [InlineData(1, 30)]
    [InlineData(2, 120)]
    [InlineData(4, 1920)]
    [InlineData(5, 3600)]
    [InlineData(1000, 3600)]
    public void Retry_delay_grows_up_to_one_hour(int attempts, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), JobQueue.RetryDelay(attempts));
}
