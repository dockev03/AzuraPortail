using AzuraPortail.Infrastructure.Jobs;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests;

public sealed class JobRunnerTests
{
    private static readonly TimeSpan _limit = TimeSpan.FromSeconds(10);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Success_closes_the_job_and_the_payload_is_readable()
    {
        await using var host = await JobTestHost.StartAsync();
        var value = 0;
        host.Handler.Action = (job, _) =>
        {
            value = job.ReadPayload<Payload>().Value;
            return Task.CompletedTask;
        };
        await host.EnqueueAsync();

        Assert.True(await host.Runner.RunNextAsync(Token));
        Assert.False(await host.Runner.RunNextAsync(Token));

        var job = Assert.Single(await host.JobsAsync());
        Assert.Equal(1, value);
        Assert.Equal(JobStatus.Done, job.Status);
        Assert.Equal(host.Time.Now, job.FinishedAt);
        Assert.Null(job.LeaseId);
    }

    [Fact]
    public async Task Failure_is_retried_later_then_kept_as_failed()
    {
        await using var host = await JobTestHost.StartAsync();
        host.Handler.Action = (_, _) => throw new InvalidOperationException("panne\0");
        await host.EnqueueAsync(maxAttempts: 2);

        await host.Runner.RunNextAsync(Token);
        var retried = Assert.Single(await host.JobsAsync());
        Assert.Equal(JobStatus.Pending, retried.Status);
        Assert.Equal(host.Time.Now.AddSeconds(30), retried.RunAt);
        Assert.False(await host.Runner.RunNextAsync(Token));

        host.Time.Now += TimeSpan.FromSeconds(30);
        await host.Runner.RunNextAsync(Token);
        var failed = Assert.Single(await host.JobsAsync());
        Assert.Equal(JobStatus.Failed, failed.Status);
        Assert.Equal(host.Time.Now, failed.FinishedAt);
        Assert.Equal("InvalidOperationException: panne", failed.LastError);
    }

    [Fact]
    public async Task A_mail_address_in_an_error_is_not_kept()
    {
        await using var host = await JobTestHost.StartAsync();
        host.Handler.Action = (_, _) =>
            throw new InvalidOperationException("550 <prenom.nom@example.test>: refusé");
        await host.EnqueueAsync(maxAttempts: 1);

        await host.Runner.RunNextAsync(Token);

        Assert.Equal("InvalidOperationException: 550 <[adresse]>: refusé",
            Assert.Single(await host.JobsAsync()).LastError);
    }

    [Fact]
    public async Task Timeout_inside_a_job_counts_as_a_failure()
    {
        await using var host = await JobTestHost.StartAsync();
        host.Handler.Action = (_, _) => throw new TaskCanceledException();
        await host.EnqueueAsync(maxAttempts: 1);

        await host.Runner.RunNextAsync(Token);

        Assert.Equal(JobStatus.Failed, Assert.Single(await host.JobsAsync()).Status);
    }

    [Fact]
    public async Task Unknown_type_is_a_visible_failure()
    {
        await using var host = await JobTestHost.StartAsync();
        await host.WithQueueAsync(queue => queue.EnqueueAsync(
            "unknown", 1, maxAttempts: 1, cancellationToken: Token));

        await host.Runner.RunNextAsync(Token);

        Assert.Equal(JobStatus.Failed, Assert.Single(await host.JobsAsync()).Status);
    }

    [Fact]
    public async Task Clean_stop_gives_the_job_back_without_using_an_attempt()
    {
        await using var host = await JobTestHost.StartAsync();
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(Token);
        host.Handler.Action = async (_, cancellationToken) =>
        {
            await stopping.CancelAsync();
            await Task.Delay(_limit, cancellationToken);
        };
        await host.EnqueueAsync();

        await host.Runner.RunNextAsync(stopping.Token);

        var job = Assert.Single(await host.JobsAsync());
        Assert.Equal(JobStatus.Pending, job.Status);
        Assert.Equal(0, job.Attempts);
    }

    [Fact]
    public async Task Lease_is_renewed_while_the_job_runs()
    {
        await using var host = await JobTestHost.StartAsync(FastRenewal);
        host.Handler.Action = async (job, cancellationToken) =>
        {
            host.Time.Now += TimeSpan.FromSeconds(30);
            var expected = host.Time.Now + FastRenewal.LeaseDuration;
            while ((await host.JobsAsync()).Single().LeasedUntil != expected)
            {
                await Task.Delay(20, cancellationToken);
            }
        };
        await host.EnqueueAsync();

        await host.Runner.RunNextAsync(Token).WaitAsync(_limit, Token);

        Assert.Equal(JobStatus.Done, Assert.Single(await host.JobsAsync()).Status);
    }

    [Fact]
    public async Task Job_stops_when_another_worker_has_taken_it()
    {
        await using var host = await JobTestHost.StartAsync(FastRenewal);
        var newLease = Guid.NewGuid();
        host.Handler.Action = async (_, cancellationToken) =>
        {
            await host.WithDbAsync(db => db.Jobs.ExecuteUpdateAsync(
                set => set.SetProperty(j => j.LeaseId, newLease), Token));
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        };
        await host.EnqueueAsync();

        await host.Runner.RunNextAsync(Token).WaitAsync(_limit, Token);

        var job = Assert.Single(await host.JobsAsync());
        Assert.Equal(JobStatus.Running, job.Status);
        Assert.Equal(newLease, job.LeaseId);
    }

    private static JobOptions FastRenewal { get; } = new() { LeaseRenewal = TimeSpan.FromMilliseconds(50) };

    private sealed record Payload(int Value);
}
