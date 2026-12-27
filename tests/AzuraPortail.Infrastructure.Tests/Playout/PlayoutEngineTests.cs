using AzuraPortail.Core;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Accounts;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Plays;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using AzuraPortail.Infrastructure.Plays;
using AzuraPortail.Infrastructure.Tests.AzuraCast;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests.Playout;

/// <summary>Le moteur du plan contre le simulateur. Départ à 12:00:00 UTC, premier titre de 215 s.</summary>
public sealed class PlayoutEngineTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static DateTimeOffset At(int hour, int minute, int second = 0) =>
        new(2026, 6, 10, hour, minute, second, TimeSpan.Zero);

    [Fact]
    public async Task A_published_item_is_sent_played_then_proven()
    {
        await using var test = await Test.StartAsync();
        var item = (await test.PublishAsync(At(12, 1), "a", "b")).Item;
        Assert.Equal(PlayoutStatus.Planned, item.Status);

        await test.RunQueueAsync();
        item = await test.ItemAsync(item.Id);
        Assert.Equal((PlayoutStatus.Synced, 2L), (item.Status, item.Revision));

        await test.AdvanceAsync(240);
        Assert.Equal(PlayoutStatus.Synced, (await test.ItemAsync(item.Id)).Status);

        await test.AdvanceAsync(60);
        item = await test.ItemAsync(item.Id);
        Assert.Equal(PlayoutStatus.Aired, item.Status);
        Assert.All(item.Media, m => Assert.Equal((PlayoutStatus.Aired, 30_000), (m.Status, m.PlayedMs)));
    }

    [Fact]
    public async Task Changes_made_together_are_sent_once_and_the_plan_is_renewed_every_five_minutes()
    {
        await using var test = await Test.StartAsync();
        await test.PublishAsync(At(13, 0), "a");
        await test.PublishAsync(At(14, 0), "b");
        await test.RunQueueAsync();
        Assert.Single(await test.JobsAsync(PlanPusher.Type));
        Assert.Equal(3, await test.PluginRevisionAsync()); // Une révision par changement, une pour l'envoi.

        test.MoveTo(At(12, 4, 59));
        await test.HandleAsync(PlanPusher.Type);
        Assert.Equal(3, await test.PluginRevisionAsync());

        test.MoveTo(At(12, 5));
        await test.HandleAsync(PlanPusher.Type);
        Assert.Equal(4, await test.PluginRevisionAsync());

        await test.PublishAsync(At(15, 0), "c");
        await test.RunQueueAsync();
        Assert.Equal(6, await test.PluginRevisionAsync());
    }

    [Fact]
    public async Task An_overlap_of_the_same_rank_is_reported_without_blocking()
    {
        await using var test = await Test.StartAsync();
        var first = await test.PublishAsync(At(13, 0), "a", "b");
        var second = await test.PublishAsync(At(13, 0, 59), "c");
        var third = await test.PublishAsync(At(13, 2), "d");

        Assert.Empty(first.Conflicts);
        Assert.Equal(first.Item.Id, Assert.Single(second.Conflicts).Id);
        Assert.Empty(third.Conflicts);
        Assert.Equal(3, await test.WithDbAsync(db => db.PlayoutItems.CountAsync(Token)));
    }

    [Fact]
    public async Task An_unknown_sound_sets_its_item_aside_and_the_rest_is_sent()
    {
        await using var test = await Test.StartAsync();
        var good = (await test.PublishAsync(At(12, 1), "a")).Item;
        var bad = (await test.PublishAsync(At(13, 0), [new PlayoutSound("absent", "X", null, TimeSpan.FromSeconds(9))])).Item;
        await test.RunQueueAsync();

        Assert.Equal(PlayoutStatus.Synced, (await test.ItemAsync(good.Id)).Status);
        bad = await test.ItemAsync(bad.Id);
        Assert.Equal((PlayoutStatus.Planned, AzuraCastErrors.UnknownMedia), (bad.Status, bad.Issue));

        // Prévenus une seule fois, les admins et les responsables seulement.
        test.MoveTo(At(12, 10));
        await test.HandleAsync(PlanPusher.Type);
        Assert.Equal(2, await test.WithDbAsync(db =>
            db.Notifications.CountAsync(n => n.Type == "playout.unknown_media", Token)));
    }

    [Fact]
    public async Task An_outage_keeps_the_change_and_never_reuses_its_revision()
    {
        await using var test = await Test.StartAsync();
        test.Simulator.Failure.Status = 503;
        var item = (await test.PublishAsync(At(13, 0), "a")).Item;
        await test.RunQueueAsync();
        Assert.Equal(PlayoutStatus.Planned, (await test.ItemAsync(item.Id)).Status);
        Assert.All(await test.JobsAsync(PlanPusher.Type), job => Assert.Equal(JobStatus.Done, job.Status));

        test.Simulator.Failure.Status = null;
        await test.HandleAsync(PlanPusher.Type);
        Assert.Equal(PlayoutStatus.Synced, (await test.ItemAsync(item.Id)).Status);
        Assert.Equal(3, await test.PluginRevisionAsync());
    }

    [Fact]
    public async Task A_restored_database_starts_again_above_the_plugin_revision()
    {
        await using var test = await Test.StartAsync();
        await test.Simulator.Plugin.PutPlanAsync(new BroadcastPlan(1, 500, At(11, 0), At(23, 0), []), Token);
        await test.PublishAsync(At(13, 0), "a");
        await test.RunQueueAsync();

        Assert.Equal(501, await test.PluginRevisionAsync());
    }

    [Fact]
    public async Task A_cancelled_item_does_not_play_and_a_started_one_is_refused()
    {
        await using var test = await Test.StartAsync();
        var cancelled = (await test.PublishAsync(At(12, 1), "a")).Item;
        var started = (await test.PublishAsync(At(12, 2), "b")).Item;
        await test.RunQueueAsync();

        await test.WithPlanAsync(plan => plan.CancelAsync(test.StationId, cancelled.Id, Token));
        await test.AdvanceAsync(220); // « b » est à l'antenne depuis 12:03:35.
        var refused = await Assert.ThrowsAsync<PlayoutException>(() =>
            test.WithPlanAsync(plan => plan.CancelAsync(test.StationId, started.Id, Token)));
        Assert.Equal(PlayoutErrors.AlreadyStarted, refused.Code);

        await test.AdvanceAsync(3600);
        Assert.Equal(PlayoutStatus.Cancelled, (await test.ItemAsync(cancelled.Id)).Status);
        Assert.Equal(PlayoutStatus.Aired, (await test.ItemAsync(started.Id)).Status);
        Assert.False(await test.WithDbAsync(db => db.Plays.AnyAsync(p => p.PlanItemId == cancelled.Id, Token)));
    }

    [Fact]
    public async Task Cancelling_is_refused_when_the_plugin_cannot_answer()
    {
        await using var test = await Test.StartAsync();
        var item = (await test.PublishAsync(At(13, 0), "a")).Item;
        var far = (await test.PublishAsync(At(13, 0).AddDays(5), "b")).Item;
        await test.RunQueueAsync();
        test.Simulator.Failure.Status = 503;

        var refused = await Assert.ThrowsAsync<PlayoutException>(() =>
            test.WithPlanAsync(plan => plan.CancelAsync(test.StationId, item.Id, Token)));
        Assert.Equal(PlayoutErrors.Unreachable, refused.Code);
        Assert.Equal(PlayoutStatus.Synced, (await test.ItemAsync(item.Id)).Status);

        // Hors des 48 h, le plugin ne le connaît pas encore.
        await test.WithPlanAsync(plan => plan.CancelAsync(test.StationId, far.Id, Token));
        Assert.Equal(PlayoutStatus.Cancelled, (await test.ItemAsync(far.Id)).Status);
    }

    [Fact]
    public async Task A_replaced_item_plays_its_new_content()
    {
        await using var test = await Test.StartAsync();
        var item = (await test.PublishAsync(At(12, 1), "a", "b")).Item;
        await test.RunQueueAsync();

        await test.WithPlanAsync(plan => plan.ReplaceAsync(
            test.StationId, item.Id, test.Request(At(12, 1), [test.Sound("c")]), Token));
        await test.RunQueueAsync();
        await test.AdvanceAsync(300);

        var played = await test.WithDbAsync(db => db.Plays.Where(p => p.PlanItemId == item.Id)
            .Select(p => p.MediaRef).ToListAsync(Token));
        Assert.Equal([test.Sound("c").MediaRef], played);
        Assert.Equal(PlayoutStatus.Aired, (await test.ItemAsync(item.Id)).Status);
    }

    [Fact]
    public async Task A_missed_item_waits_for_the_window_and_for_an_up_to_date_journal()
    {
        await using var test = await Test.StartAsync();
        await test.HandleAsync(PlayCollector.Type);
        test.Simulator.Station.Write(s => s.SetLive(true, "Studio")); // Rien ne passe en H24.
        var item = (await test.PublishAsync(At(12, 1), "a")).Item; // Fenêtre jusqu'à 12:16, un son de 30 s.
        await test.RunQueueAsync();

        test.Simulator.Failure.Status = 503;
        test.MoveTo(At(14, 0));
        await test.CollectAndSettleAsync();
        Assert.Equal(PlayoutStatus.Synced, (await test.ItemAsync(item.Id)).Status);

        test.Simulator.Failure.Status = null;
        await test.CollectAndSettleAsync();
        item = await test.ItemAsync(item.Id);
        Assert.Equal(PlayoutStatus.Missed, item.Status);
        Assert.Equal(PlayoutStatus.Missed, item.Media[0].Status);

        // Preuve arrivée ensuite : c'est elle qui a raison.
        test.MoveTo(At(15, 0));
        await test.AddStudioPlayAsync(item, 0, At(12, 5), 30);
        await test.HandleAsync(PlanSettler.Type);
        Assert.Equal(PlayoutStatus.Aired, (await test.ItemAsync(item.Id)).Status);
    }

    [Fact]
    public async Task The_window_grace_is_exact()
    {
        await using var test = await Test.StartAsync();
        test.Simulator.Station.Write(s => s.SetLive(true, "Studio"));
        var item = (await test.PublishAsync(At(12, 1), "a")).Item;
        await test.RunQueueAsync();

        test.MoveTo(At(12, 31, 29));
        await test.CollectAndSettleAsync();
        Assert.Equal(PlayoutStatus.Synced, (await test.ItemAsync(item.Id)).Status);

        test.MoveTo(At(12, 31, 30));
        await test.CollectAndSettleAsync();
        Assert.Equal(PlayoutStatus.Missed, (await test.ItemAsync(item.Id)).Status);
    }

    [Fact]
    public async Task A_spot_cut_by_a_strict_item_then_resumed_is_aired_and_marked()
    {
        await using var test = await Test.StartAsync();
        var spot = (await test.PublishAsync(At(12, 1), "a")).Item; // À l'antenne à 12:03:35.
        var strict = (await test.PublishAsync(
            At(12, 4), [test.Sound("b")], PlayoutMode.Strict, PlayoutSource.Segment)).Item;
        await test.RunQueueAsync();
        await test.AdvanceAsync(400);

        spot = await test.ItemAsync(spot.Id);
        Assert.Equal((PlayoutStatus.Aired, true), (spot.Status, spot.Interrupted));
        Assert.Equal(30_000, spot.Media[0].PlayedMs);
        Assert.Equal(2, await test.WithDbAsync(db => db.Plays.CountAsync(p => p.MediaRef == spot.Media[0].MediaRef, Token)));
        strict = await test.ItemAsync(strict.Id);
        Assert.Equal((PlayoutStatus.Aired, false), (strict.Status, strict.Interrupted));
    }

    [Fact]
    public async Task An_item_cut_by_a_live_beyond_its_window_is_partial()
    {
        await using var test = await Test.StartAsync();
        var item = (await test.PublishAsync(At(12, 1), "a", "b")).Item; // 12:03:35 et 12:04:05.
        await test.RunQueueAsync();
        await test.AdvanceAsync(250);
        test.Simulator.Station.Write(s => s.SetLive(true, "Studio"));
        await test.AdvanceAsync(3600);

        item = await test.ItemAsync(item.Id);
        Assert.Equal(PlayoutStatus.Partial, item.Status);
        Assert.Equal([PlayoutStatus.Aired, PlayoutStatus.Partial], item.Media.Select(m => m.Status));
        Assert.Equal(5000, item.Media[1].PlayedMs);
    }

    [Fact]
    public async Task After_a_live_the_h24_plays_only_what_the_studio_did_not()
    {
        await using var test = await Test.StartAsync();
        test.Simulator.Station.Write(s => s.SetLive(true, "Studio"));
        await test.HandleAsync(LiveMonitor.Type);
        var session = await test.SessionAsync();
        Assert.Equal((LiveSource.AzuraCast, null), (session.Source, session.EndedAt));

        var studio = (await test.PublishAsync(At(12, 1), "a", "b")).Item;
        var left = (await test.PublishAsync(At(12, 3), "c")).Item;
        await test.RunQueueAsync();

        // Commencé au studio, même en partie : le H24 ne le rejoue pas.
        test.MoveTo(At(12, 5));
        await test.AddStudioPlayAsync(studio, 0, At(12, 2), 30);
        await test.HandleAsync(PlanSettler.Type);
        await test.RunQueueAsync();

        test.Simulator.Station.Write(s => s.SetLive(false, ""));
        var before = await test.PluginRevisionAsync();
        await test.HandleAsync(LiveMonitor.Type);
        Assert.Equal(At(12, 5), (await test.SessionAsync()).EndedAt);
        await test.RunQueueAsync();
        Assert.Equal(before + 2, await test.PluginRevisionAsync());

        await test.AdvanceAsync(3600);
        Assert.Equal(PlayoutStatus.Partial, (await test.ItemAsync(studio.Id)).Status);
        Assert.Equal(PlayoutStatus.Aired, (await test.ItemAsync(left.Id)).Status);
        Assert.False(await test.WithDbAsync(db =>
            db.Plays.AnyAsync(p => p.PlanItemId == studio.Id && p.Origin == PlayOrigin.H24, Token)));
    }

    [Fact]
    public async Task The_studio_signal_wins_and_an_unreachable_azuracast_changes_nothing()
    {
        await using var test = await Test.StartAsync();
        await test.StudioAsync(true);
        await test.HandleAsync(LiveMonitor.Type); // AzuraCast ne voit pas de direct.
        Assert.Equal((LiveSource.Studio, null), ((await test.SessionAsync()).Source, (await test.SessionAsync()).EndedAt));

        test.Simulator.Failure.Status = 503;
        test.MoveTo(At(12, 10));
        await test.HandleAsync(LiveMonitor.Type);
        Assert.Null((await test.SessionAsync()).EndedAt);

        test.Simulator.Failure.Status = null;
        await test.HandleAsync(LiveMonitor.Type);
        Assert.Equal(At(12, 10), (await test.SessionAsync()).EndedAt);
    }

    [Theory]
    [InlineData(PlayoutSource.AdBreak)]
    [InlineData(PlayoutSource.Segment)]
    [InlineData(PlayoutSource.Fallback)]
    [InlineData(PlayoutSource.Clock)]
    public async Task A_long_outage_never_announces_anything_as_aired(string source)
    {
        await using var test = await Test.StartAsync();
        await test.HandleAsync(PlayCollector.Type);
        test.Simulator.Station.Write(s => s.SetLive(true, "Studio")); // Rien ne passe en H24.
        var item = (await test.PublishAsync(At(13, 0), [test.Sound("a")], source: source)).Item;
        await test.RunQueueAsync();

        // Deux jours sans AzuraCast ni plugin : ni diffusé ni manqué, faute de journal à lire.
        test.Simulator.Failure.Status = 503;
        foreach (var hours in new[] { 2, 12, 24, 48 })
        {
            test.MoveTo(At(13, 0).AddHours(hours));
            await test.CollectAndSettleAsync();
            Assert.Equal(PlayoutStatus.Synced, (await test.ItemAsync(item.Id)).Status);
        }

        test.Simulator.Failure.Status = null;
        await test.CollectAndSettleAsync();

        var settled = await test.ItemAsync(item.Id);
        Assert.Equal(source == PlayoutSource.Clock ? PlayoutStatus.Cancelled : PlayoutStatus.Missed, settled.Status);
        Assert.NotEqual(PlayoutStatus.Aired, settled.Media[0].Status);
    }

    [Fact]
    public async Task Without_a_station_the_jobs_do_nothing()
    {
        await using var test = await Test.StartAsync(withStation: false);
        await test.HandleAsync(PlanPusher.Type);
        await test.HandleAsync(PlanSettler.Type);
        await test.HandleAsync(LiveMonitor.Type);

        Assert.Equal(0, await test.WithDbAsync(db => db.PlayoutStates.CountAsync(Token)));
    }

    private sealed class Test : IAsyncDisposable
    {
        private readonly JobTestHost _host;
        private readonly Dictionary<string, PlayoutSound> _sounds = [];

        private Test(JobTestHost host, SimulatorHost simulator)
        {
            _host = host;
            Simulator = simulator;
        }

        public SimulatorHost Simulator { get; }

        public Guid StationId { get; private set; }

        public static async Task<Test> StartAsync(bool withStation = true)
        {
            var simulator = new SimulatorHost();
            simulator.Start();
            var host = await JobTestHost.StartAsync(configure: services => services
                .AddSingleton(simulator.Plugin)
                .AddSingleton(simulator.Native));
            var test = new Test(host, simulator);
            if (withStation)
            {
                var station = new Station { Name = "Radio", TimeZone = "Europe/Paris", Language = "fr" };
                test.StationId = station.Id;
                await test.WithDbAsync(async db =>
                {
                    db.Stations.Add(station);
                    db.Users.AddRange(
                        User(station, "admin", Role.Admin),
                        User(station, "manager", Role.StationManager),
                        User(station, "host", Role.Host));
                    return await db.SaveChangesAsync(Token);
                });
            }

            return test;
        }

        public void MoveTo(DateTimeOffset now) => _host.Time.Now = Simulator.Time.Now = now;

        /// <summary>Avance par pas de 30 s, avec la collecte et le jugement à chaque pas.</summary>
        public async Task AdvanceAsync(int seconds)
        {
            var end = _host.Time.Now.AddSeconds(seconds);
            while (_host.Time.Now < end)
            {
                var next = _host.Time.Now.AddSeconds(30);
                MoveTo(next < end ? next : end);
                await CollectAndSettleAsync();
            }
        }

        public async Task CollectAndSettleAsync()
        {
            await HandleAsync(PlayCollector.Type);
            await HandleAsync(PlanSettler.Type);
        }

        public Task HandleAsync(string type) => _host.WithScopeAsync(async services =>
        {
            await services.GetRequiredKeyedService<IJobHandler>(type)
                .HandleAsync(new Job { Type = type, Payload = "{}" }, Token);
            return 0;
        });

        /// <summary>Exécute les travaux en attente, comme le worker.</summary>
        public async Task RunQueueAsync()
        {
            while (await _host.Runner.RunNextAsync(Token))
            {
            }

            // Les e-mails de notification échouent ici, faute de serveur SMTP.
            Assert.DoesNotContain(await _host.JobsAsync(), job => job.Type == PlanPusher.Type && job.LastError is not null);
        }

        public async Task<List<Job>> JobsAsync(string type) =>
            [.. (await _host.JobsAsync()).Where(job => job.Type == type)];

        public PlayoutSound Sound(string name)
        {
            if (!_sounds.TryGetValue(name, out var sound))
            {
                sound = new PlayoutSound(Simulator.AddSound(name), name, "Simulateur", TimeSpan.FromSeconds(30));
                _sounds.Add(name, sound);
            }

            return sound;
        }

        public PlayoutRequest Request(
            DateTimeOffset dueAt,
            IReadOnlyList<PlayoutSound> media,
            string mode = PlayoutMode.Soft,
            string source = PlayoutSource.AdBreak) =>
            new(source, "Écran", dueAt, dueAt.AddMinutes(15), mode, media);

        public Task<PublishedItem> PublishAsync(DateTimeOffset dueAt, params string[] sounds) =>
            PublishAsync(dueAt, [.. sounds.Select(Sound)]);

        public async Task<PublishedItem> PublishAsync(
            DateTimeOffset dueAt,
            IReadOnlyList<PlayoutSound> media,
            string mode = PlayoutMode.Soft,
            string source = PlayoutSource.AdBreak) => await _host.WithScopeAsync(services => services
                .GetRequiredService<PlayoutPlan>()
                .PublishAsync(StationId, Request(dueAt, media, mode, source), Token));

        public Task WithPlanAsync(Func<PlayoutPlan, Task> action) => _host.WithScopeAsync(async services =>
        {
            await action(services.GetRequiredService<PlayoutPlan>());
            return 0;
        });

        public Task StudioAsync(bool live) => _host.WithScopeAsync(async services =>
        {
            await services.GetRequiredService<LiveMonitor>().UpdateAsync(StationId, LiveSource.Studio, live, Token);
            return 0;
        });

        /// <summary>Passage tel que l'écrit <c>PUT /plays</c>.</summary>
        public Task AddStudioPlayAsync(PlayoutItem item, int position, DateTimeOffset startedAt, int seconds) =>
            WithDbAsync(db =>
            {
                db.Plays.Add(new Play
                {
                    StationId = StationId,
                    EventId = Guid.NewGuid().ToString(),
                    Origin = PlayOrigin.Studio,
                    StartedAt = startedAt,
                    EndedAt = startedAt.AddSeconds(seconds),
                    PlanItemId = item.Id,
                    MediaPosition = position,
                });
                return db.SaveChangesAsync(Token);
            });

        public Task<PlayoutItem> ItemAsync(Guid id) => WithDbAsync(db => db.PlayoutItems.AsNoTracking()
            .Include(i => i.Media.OrderBy(m => m.Position)).SingleAsync(i => i.Id == id, Token));

        public Task<LiveSession> SessionAsync() => WithDbAsync(db => db.LiveSessions.AsNoTracking().SingleAsync(Token));

        public async Task<long> PluginRevisionAsync() => (await Simulator.Plugin.GetHealthAsync(Token)).PlanRevision;

        public Task<T> WithDbAsync<T>(Func<PortalDbContext, Task<T>> action) => _host.WithScopeAsync(
            services => action(services.GetRequiredService<PortalDbContext>()));

        public async ValueTask DisposeAsync()
        {
            await _host.DisposeAsync();
            await Simulator.DisposeAsync();
        }

        private static AppUser User(Station station, string name, Role role)
        {
            var user = new AppUser { StationId = station.Id, Email = $"{name}@radio.test", Name = name };
            user.Grants.Add(new RoleGrant { StationId = station.Id, UserId = user.Id, Role = role });
            return user;
        }
    }
}
