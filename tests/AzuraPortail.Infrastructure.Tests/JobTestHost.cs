using AzuraPortail.Infrastructure.Ads;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Montage;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Planning;
using AzuraPortail.Infrastructure.Playout;
using AzuraPortail.Infrastructure.Plays;
using AzuraPortail.Infrastructure.Segments;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests;

/// <summary>Services du portail sur une base jetable, avec une heure réglée à la main.</summary>
internal sealed class JobTestHost : IAsyncDisposable
{
    public const string TestType = "test.job";

    private readonly ServiceProvider _services;

    private JobTestHost(ServiceProvider services, ManualTime time, TestHandler handler)
    {
        _services = services;
        Time = time;
        Handler = handler;
    }

    public ManualTime Time { get; }

    public TestHandler Handler { get; }

    public JobRunner Runner => _services.GetRequiredService<JobRunner>();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static async Task<JobTestHost> StartAsync(
        JobOptions? options = null,
        Action<IServiceCollection>? configure = null)
    {
        // PostgreSQL de compose.dev.yml, ou celui désigné par TEST_POSTGRES.
        var server = Environment.GetEnvironmentVariable("TEST_POSTGRES")
            ?? "Host=127.0.0.1;Port=5432;Username=azuraportail";
        var time = new ManualTime();
        var handler = new TestHandler();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Portal"] = $"{server};Database=test_{Guid.NewGuid():N}",
                ["Portal:PublicUrl"] = "https://portail.test",
                ["Portal:SecretKey"] = Convert.ToBase64String([.. Enumerable.Repeat((byte)7, 32)]),
            })
            .Build());
        services.AddLogging();
        services.AddSingleton<TimeProvider>(time);
        services.AddSingleton(options ?? new JobOptions());
        services.AddPortalInfrastructure();
        var registered = services.Where(d => d.ImplementationInstance is PeriodicJob)
            .Select(d => (PeriodicJob)d.ImplementationInstance!).ToList();

        // Les essais de tâches périodiques comptent leurs propres travaux : la collecte, le plan et les chroniques ont les leurs.
        services.RemoveAll<PeriodicJob>();
        foreach (var job in registered.Where(job => job.Type is not (
            PlayCollector.Type or PlanPusher.Type or PlanSettler.Type or LiveMonitor.Type or SendSegments.Type
            or SendVoiceTracks.Type or AzuraPortail.Infrastructure.Music.SendPreparedShows.Type or StudioHandover.Type or MontageWatcher.Type or PlanningWatcher.Type
            or SlotWatcher.Type or AzuraPortail.Infrastructure.Recordings.RecordingWatcher.Type
            or AzuraPortail.Infrastructure.Recordings.SendRecordings.Type or AzuraPortail.Infrastructure.Reports.SendShowReports.Type or SendAdBreaks.Type or SettleAds.Type or ListenerSampler.Type
            or AzuraPortail.Infrastructure.Statistics.ListenerStatsCollector.Type
            or AzuraPortail.Infrastructure.Music.LibrarySync.Type or AzuraPortail.Infrastructure.Music.PlaylistFeed.Type
            or AzuraPortail.Infrastructure.Music.ClockPlanner.Type
            or AzuraPortail.Infrastructure.Supervision.SupervisionWatcher.Type)))
        {
            services.AddSingleton(job);
        }
        services.AddKeyedSingleton<IJobHandler>(TestType, handler);
        configure?.Invoke(services);

        var host = new JobTestHost(services.BuildServiceProvider(), time, handler);
        await host.WithDbAsync(db => db.Database.MigrateAsync(Token));
        return host;
    }

    public async Task<T> WithQueueAsync<T>(Func<JobQueue, Task<T>> action)
    {
        await using var scope = _services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<JobQueue>());
    }

    public async Task<T> WithScopeAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = _services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    public async Task WithDbAsync(Func<PortalDbContext, Task> action)
    {
        await using var scope = _services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<PortalDbContext>());
    }

    public async Task ScheduleAsync()
    {
        await using var scope = _services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<PeriodicJobScheduler>().EnqueueDueAsync(Token);
    }

    public Task<bool> EnqueueAsync(string? dedupKey = null, int maxAttempts = 5, DateTimeOffset? runAt = null) =>
        WithQueueAsync(queue => queue.EnqueueAsync(
            TestType,
            new { Value = 1 },
            runAt: runAt,
            dedupKey: dedupKey,
            maxAttempts: maxAttempts,
            cancellationToken: Token));

    public Task<Job?> ClaimAsync() => WithQueueAsync(queue => queue.ClaimAsync(Token));

    public async Task<List<Job>> JobsAsync()
    {
        List<Job> jobs = [];
        await WithDbAsync(async db => jobs = await db.Jobs.AsNoTracking().OrderBy(j => j.RunAt).ToListAsync(Token));
        return jobs;
    }

    public async ValueTask DisposeAsync()
    {
        await WithDbAsync(db => db.Database.EnsureDeletedAsync(CancellationToken.None));
        await _services.DisposeAsync();
    }
}

/// <summary>Heure fixe, avancée par le test. Les minuteries restent réelles.</summary>
internal sealed class ManualTime : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;
}

internal sealed class TestHandler : IJobHandler
{
    public Func<Job, CancellationToken, Task> Action { get; set; } = (_, _) => Task.CompletedTask;

    public Task HandleAsync(Job job, CancellationToken cancellationToken) => Action(job, cancellationToken);
}
