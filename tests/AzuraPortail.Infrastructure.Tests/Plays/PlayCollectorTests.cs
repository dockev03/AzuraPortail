using System.Globalization;
using System.Net;
using AzuraPortail.Core;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Accounts;
using AzuraPortail.Core.Notifications;
using AzuraPortail.Core.Plays;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Plays;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests.Plays;

public sealed class PlayCollectorTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_play_sent_ten_times_is_counted_once()
    {
        await using var test = await Test.StartAsync();
        test.Plugin.Add(1, 2);

        for (var i = 0; i < 10; i++)
        {
            await test.CollectAsync();
        }

        Assert.Equal(2, await test.CountAsync());

        // Curseur ramené en arrière (reprise après coupure) : les mêmes passages sont relus, sans doublon.
        await test.WithDbAsync(db => db.PlayCursors.ExecuteUpdateAsync(
            set => set.SetProperty(c => c.Cursor, (string?)null), Token));
        await test.CollectAsync();
        Assert.Equal(2, await test.CountAsync());
    }

    [Fact]
    public async Task Plays_are_stored_in_the_common_format_and_the_cursor_advances()
    {
        await using var test = await Test.StartAsync();
        test.Plugin.Add(7, 1);

        await test.CollectAsync();

        var play = await test.WithDbAsync(db => db.Plays.AsNoTracking().SingleAsync(Token));
        Assert.Equal("h24:7", play.EventId);
        Assert.Equal(PlayOrigin.H24, play.Origin);
        Assert.Equal(test.Plugin.Plays[0].StartedAt, play.StartedAt);
        Assert.Equal("media7", play.MediaRef);
        Assert.Equal(37, play.Listeners);
        Assert.Equal("7", (await test.CursorAsync())!.Cursor);
    }

    [Fact]
    public async Task More_than_one_page_is_read_in_a_single_run()
    {
        await using var test = await Test.StartAsync();
        test.Plugin.Add(1, 1200);

        await test.CollectAsync();

        Assert.Equal(1200, await test.CountAsync());
        Assert.Equal("1200", (await test.CursorAsync())!.Cursor);
    }

    [Fact]
    public async Task A_short_outage_opens_no_gap_and_a_long_one_is_filled_on_return()
    {
        await using var test = await Test.StartAsync();
        test.Plugin.Add(1, 2);
        await test.CollectAsync();

        test.Plugin.Failure = new AzuraCastException(AzuraCastErrors.Unreachable, "injoignable");
        test.Time.Now += PlayCollector.GapThreshold - TimeSpan.FromSeconds(1);
        await test.CollectAsync();
        Assert.Empty(await test.GapsAsync());

        var lastSuccess = (await test.CursorAsync())!.LastSuccessAt!.Value;
        test.Time.Now += TimeSpan.FromSeconds(1);
        await test.CollectAsync();
        await test.CollectAsync();
        var open = Assert.Single(await test.GapsAsync());
        Assert.Equal(PlayGapStatus.Open, open.Status);
        Assert.Equal(lastSuccess, open.StartedAt);

        test.Plugin.Add(3, 4);
        test.Plugin.Failure = null;
        test.Time.Now += TimeSpan.FromMinutes(10);
        await test.CollectAsync();

        var filled = Assert.Single(await test.GapsAsync());
        Assert.Equal(PlayGapStatus.Filled, filled.Status);
        Assert.Equal(test.Time.Now, filled.EndedAt);
        Assert.Equal(6, await test.CountAsync());
        Assert.Empty(await test.NotificationsAsync());
    }

    [Fact]
    public async Task An_unreachable_source_never_reached_opens_no_gap_and_does_not_fail_the_job()
    {
        await using var test = await Test.StartAsync();
        test.Plugin.Failure = new AzuraCastException(AzuraCastErrors.NotConfigured, "non configuré");
        test.Time.Now += TimeSpan.FromHours(1);

        await test.CollectAsync();

        Assert.Empty(await test.GapsAsync());
        Assert.Null(await test.CursorAsync());
    }

    [Fact]
    public async Task A_cursor_no_longer_covered_is_reported_to_admins_and_managers_and_read_again()
    {
        await using var test = await Test.StartAsync();
        test.Plugin.Add(1, 3);
        await test.CollectAsync();
        test.Time.Now += TimeSpan.FromHours(2);
        test.Plugin.RejectCursor = true;

        await test.CollectAsync();

        var gap = Assert.Single(await test.GapsAsync());
        Assert.Equal(PlayGapStatus.Lost, gap.Status);
        Assert.Equal(test.Time.Now, gap.EndedAt);
        var notified = await test.NotificationsAsync();
        Assert.Equal(["admin", "manager"], notified.Select(n => n.Name).Order());
        Assert.All(notified, n => Assert.Equal(NotificationTypeCodes.PlaysLost, n.Type));
        Assert.Null((await test.CursorAsync())!.Cursor);

        // Relue depuis le début, sans doublon, et le trou perdu ne se rouvre pas.
        test.Plugin.RejectCursor = false;
        await test.CollectAsync();
        Assert.Equal(3, await test.CountAsync());
        Assert.Single(await test.GapsAsync());
    }

    [Fact]
    public void The_collection_runs_every_thirty_seconds()
    {
        var services = new ServiceCollection();
        services.AddPortalInfrastructure();
        using var provider = services.BuildServiceProvider();

        var job = Assert.Single(provider.GetServices<PeriodicJob>(), job => job.Type == PlayCollector.Type);
        Assert.Equal(1, job.MaxAttempts);
        var now = new DateTimeOffset(2026, 6, 10, 12, 0, 59, TimeSpan.Zero);
        Assert.Equal(new DateTimeOffset(2026, 6, 10, 12, 0, 30, TimeSpan.Zero), job.LatestSlot(now, null));
    }

    private static class NotificationTypeCodes
    {
        public const string PlaysLost = "supervision.plays_lost";
    }

    private sealed class Test : IAsyncDisposable
    {
        private readonly JobTestHost _host;

        private Test(JobTestHost host, FakePlugin plugin)
        {
            _host = host;
            Plugin = plugin;
        }

        public FakePlugin Plugin { get; }

        public ManualTime Time => _host.Time;

        public static async Task<Test> StartAsync()
        {
            var plugin = new FakePlugin();
            var host = await JobTestHost.StartAsync(
                configure: services => services.AddSingleton<IAzuraCastPluginClient>(plugin));
            var test = new Test(host, plugin);
            await host.WithDbAsync(async db =>
            {
                var station = new Station { Name = "Radio", TimeZone = "Europe/Paris", Language = "fr" };
                db.Stations.Add(station);
                db.Users.AddRange(
                    User(station, "admin", Role.Admin),
                    User(station, "manager", Role.StationManager),
                    User(station, "host", Role.Host));
                await db.SaveChangesAsync(Token);
            });
            return test;
        }

        public Task CollectAsync() => _host.WithScopeAsync(async services =>
        {
            await services.GetRequiredKeyedService<IJobHandler>(PlayCollector.Type)
                .HandleAsync(new Job { Type = PlayCollector.Type, Payload = "{}" }, Token);
            return 0;
        });

        public async Task<T> WithDbAsync<T>(Func<AzuraPortail.Infrastructure.Persistence.PortalDbContext, Task<T>> action)
        {
            var result = default(T);
            await _host.WithDbAsync(async db => result = await action(db));
            return result!;
        }

        public Task<int> CountAsync() => WithDbAsync(db => db.Plays.CountAsync(Token));

        public Task<PlayCursor?> CursorAsync() =>
            WithDbAsync(db => db.PlayCursors.AsNoTracking().SingleOrDefaultAsync(Token));

        public Task<List<PlayGap>> GapsAsync() =>
            WithDbAsync(db => db.PlayGaps.AsNoTracking().OrderBy(g => g.StartedAt).ToListAsync(Token));

        public async Task<List<(string Name, string Type)>> NotificationsAsync() =>
            await WithDbAsync(async db => (await db.Notifications
                .Join(db.Users, n => n.UserId, u => u.Id, (n, u) => new { u.Name, n.Type })
                .ToListAsync(Token)).Select(n => (n.Name, n.Type)).ToList());

        public ValueTask DisposeAsync() => _host.DisposeAsync();

        private static AppUser User(Station station, string name, Role role)
        {
            var user = new AppUser { StationId = station.Id, Email = $"{name}@radio.test", Name = name };
            user.Grants.Add(new RoleGrant { StationId = station.Id, UserId = user.Id, Role = role });
            return user;
        }
    }

    private sealed class FakePlugin : IAzuraCastPluginClient
    {
        public Task<PluginQueue> GetQueueAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PluginAudience> GetAudienceAsync(
            IReadOnlyList<AudienceWindow> windows, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        private static readonly DateTimeOffset Start = new(2026, 6, 10, 8, 0, 0, TimeSpan.Zero);

        public List<PluginPlay> Plays { get; } = [];

        public Exception? Failure { get; set; }

        public bool RejectCursor { get; set; }

        /// <summary>Ajoute <paramref name="count"/> passages à partir de l'identifiant <paramref name="first"/>.</summary>
        public void Add(long first, int count)
        {
            for (var id = first; id < first + count; id++)
            {
                Plays.Add(new PluginPlay(
                    id, null, null, $"media{id}", Start.AddMinutes(id), Start.AddMinutes(id).AddSeconds(30), 37, false));
            }
        }

        public Task<PlayPage> GetPlaysAsync(string? after, int limit, CancellationToken cancellationToken)
        {
            if (Failure is not null)
            {
                throw Failure;
            }

            if (RejectCursor && after is not null)
            {
                throw new AzuraCastException("invalid_cursor", "Curseur illisible.", HttpStatusCode.BadRequest);
            }

            var cursor = after is null ? 0 : long.Parse(after, CultureInfo.InvariantCulture);
            List<PluginPlay> page = [.. Plays.Where(p => p.HistoryId > cursor).OrderBy(p => p.HistoryId).Take(limit)];
            var next = page.Count > 0 ? page[^1].HistoryId : cursor;
            return Task.FromResult(new PlayPage(next.ToString(CultureInfo.InvariantCulture), page));
        }

        public Task<PluginHealth> GetHealthAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task PutPlanAsync(BroadcastPlan plan, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task PutItemAsync(PlanItem item, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task DeleteItemAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
