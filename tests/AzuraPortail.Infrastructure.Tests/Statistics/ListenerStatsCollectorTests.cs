using AzuraPortail.Core;
using AzuraPortail.Core.Accounts;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Plays;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Core.Segments;
using AzuraPortail.Core.Statistics;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Statistics;
using AzuraPortail.Infrastructure.Tests.AzuraCast;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests.Statistics;

/// <summary>Collecte de l'historique d'audience (PIL-06). Il est 14 h à Paris, le mercredi 10 juin 2026.</summary>
public sealed class ListenerStatsCollectorTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_first_run_archives_days_weeks_and_months_once()
    {
        await using var test = await Test.StartAsync(since: Utc(5, 1, 6));

        await test.CollectAsync();
        var calls = test.Plugin.Calls.Count;
        await test.CollectAsync();

        var periods = await test.PeriodsAsync();
        Assert.Equal(40, periods.Count(p => p.Span == StatSpan.Day)); // du 1er mai au 9 juin
        Assert.Equal(6, periods.Count(p => p.Span == StatSpan.Week)); // du 27 avril au 7 juin
        Assert.Equal(new(2026, 5, 1), Assert.Single(periods, p => p.Span == StatSpan.Month).StartsOn);
        Assert.Equal(calls, test.Plugin.Calls.Count); // plus rien à demander
        var day = periods.First(p => p.Span == StatSpan.Day);
        Assert.Equal((5, 8, 3600L), (day.Listeners, day.Connections, day.ListenSeconds));
        Assert.Equal((1, 1, 60L), (day.BotListeners, day.BotConnections, day.BotSeconds));
        Assert.Contains(day.Lines, l => l is { Dimension: "city", Country: "FR", Region: "Normandy", Value: "Caen" });
        Assert.Contains(day.Lines, l => l is { Dimension: "country", Value: "" }); // l'inconnu est gardé
    }

    [Fact]
    public async Task Days_follow_the_station_clock_when_it_changes()
    {
        await using var test = await Test.StartAsync(since: Utc(10, 20, 6));
        test.Time.Now = Utc(10, 27, 8);

        await test.CollectAsync();

        var autumn = (await test.PeriodsAsync()).Single(
            p => p.Span == StatSpan.Day && p.StartsOn == new DateOnly(2026, 10, 25));
        Assert.Equal(25 * 3600, autumn.AirSeconds);
        Assert.Contains(test.Plugin.Calls, c => c.Count == 1
            && c[0].From == Utc(10, 24, 22) && c[0].To == Utc(10, 25, 23));
    }

    [Fact]
    public async Task An_outage_is_caught_up_and_what_azuracast_erased_meanwhile_is_a_gap()
    {
        await using var test = await Test.StartAsync(since: Utc(6, 5, 6));
        await test.CollectAsync();
        var before = (await test.PeriodsAsync()).Count;

        test.Plugin.Failure = new AzuraCastException(AzuraCastErrors.Unreachable, "injoignable");
        test.Time.Now = Utc(6, 13, 12);
        await test.CollectAsync();
        Assert.Equal(before, (await test.PeriodsAsync()).Count); // rien d'écrit, rien d'inventé

        test.Plugin.Failure = null;
        await test.CollectAsync();
        Assert.All(await test.PeriodsAsync(StatSpan.Day), p => Assert.Equal(StatStatus.Collected, p.Status));

        // Portail arrêté trois mois : AzuraCast n'en garde que deux.
        test.Time.Now = Utc(9, 15, 12);
        test.Plugin.Since = Utc(7, 17, 12);
        await test.CollectAsync();

        var days = await test.PeriodsAsync(StatSpan.Day);
        var gaps = days.Where(p => p.Status == StatStatus.Missing).ToList();
        Assert.Equal(new DateOnly(2026, 6, 13), gaps[0].StartsOn);
        Assert.Equal(new DateOnly(2026, 7, 18), gaps[^1].StartsOn);
        Assert.All(gaps, p => Assert.Equal((StatCause.Expired, null), (p.Cause, p.Listeners)));
        // Chaque jour a sa ligne : relevé, ou trou.
        Assert.Equal(days.Count, days[^1].StartsOn.DayNumber - days[0].StartsOn.DayNumber + 1);
    }

    [Fact]
    public async Task Erased_connections_are_a_gap_never_a_zero()
    {
        await using var test = await Test.StartAsync(since: Utc(6, 8, 6));
        await test.CollectAsync();
        test.Time.Now = Utc(6, 11, 12);

        // « no_ip » : AzuraCast vide sa table. Rien n'est demandé, rien n'est écrit.
        test.Plugin.Settings = new("no_ip", 60);
        await test.CollectAsync();
        Assert.DoesNotContain(await test.PeriodsAsync(), p => p.StartsOn == new DateOnly(2026, 6, 10));

        // Remis sur « all » le 11 : le portail avait vu des auditeurs le 10, leurs écoutes ont disparu.
        await test.SampleAsync(Utc(6, 10, 10), listeners: 4);
        test.Plugin.Settings = new("all", 60);
        test.Plugin.Since = Utc(6, 11, 9);
        await test.CollectAsync();

        var lost = (await test.PeriodsAsync(StatSpan.Day)).Single(p => p.StartsOn == new DateOnly(2026, 6, 10));
        Assert.Equal((StatStatus.Missing, StatCause.Purged, null), (lost.Status, lost.Cause, lost.Listeners));
        Assert.Empty(lost.Lines);
    }

    [Fact]
    public async Task A_station_never_heard_starts_no_history()
    {
        await using var test = await Test.StartAsync(since: null);

        await test.CollectAsync();

        Assert.Empty(await test.PeriodsAsync());
    }

    [Fact]
    public async Task Shows_are_measured_on_their_slots_and_segments_on_proven_plays()
    {
        await using var test = await Test.StartAsync(since: Utc(5, 1, 6));
        var show = await test.AddShowAsync("Matinale", ShowKind.Program);
        var segment = await test.AddShowAsync("Météo", ShowKind.Segment);
        await test.PublishAsync(show, DayOfWeek.Wednesday, 7);
        await test.AirAsync(segment, Utc(6, 3, 5), seconds: 90);
        await test.AirAsync(segment, Utc(6, 9, 5), seconds: 90); // la veille : le studio peut encore en renvoyer

        await test.CollectAsync();

        var days = await test.PeriodsAsync(StatSpan.Day, show);
        Assert.Equal([new(2026, 5, 6), new(2026, 5, 13), new(2026, 5, 20), new(2026, 5, 27), new(2026, 6, 3)],
            days.Select(p => p.StartsOn));
        Assert.All(days, p => Assert.Equal(3600, p.AirSeconds));
        // Le mois est demandé en une fois : un fidèle de quatre semaines y compte pour un.
        Assert.Equal(4 * 3600, Assert.Single(await test.PeriodsAsync(StatSpan.Month, show)).AirSeconds);
        Assert.Contains(test.Plugin.Calls, c => c.Count == 4 && c[0].From == Utc(5, 6, 5) && c[0].To == Utc(5, 6, 6));

        var aired = Assert.Single(await test.PeriodsAsync(StatSpan.Day, segment));
        Assert.Equal((new DateOnly(2026, 6, 3), 90L), (aired.StartsOn, aired.AirSeconds));

        test.Time.Now += TimeSpan.FromDays(2);
        await test.CollectAsync();
        Assert.Equal(2, (await test.PeriodsAsync(StatSpan.Day, segment)).Count);
    }

    [Fact]
    public async Task The_first_run_is_spread_over_several()
    {
        await using var test = await Test.StartAsync(since: Utc(1, 1, 6).AddYears(-1));
        test.Plugin.Settings = new("all", 0);

        await test.CollectAsync();
        Assert.InRange(test.Plugin.Calls.Count, 1, ListenerStatsCollector.MaxCalls + 1);
        await test.CollectAsync();

        var days = await test.PeriodsAsync(StatSpan.Day);
        Assert.Equal(new DateOnly(2026, 6, 9), days[^1].StartsOn);
        Assert.Equal(days.Count, days[^1].StartsOn.DayNumber - days[0].StartsOn.DayNumber + 1);
    }

    [Fact]
    public async Task The_simulator_follows_the_contract()
    {
        await using var sim = new SimulatorHost();
        sim.Start();
        var day = new AudienceWindow(Utc(6, 9, 0), Utc(6, 10, 0));

        var result = await sim.Plugin.GetAudienceAsync([day], Token);
        Assert.Equal(result.Totals.Listeners, result.Breakdown.Where(l => l.Dimension == "country").Sum(l => l.Listeners));
        Assert.Equal(new(PluginAudienceSettings.All, 60), (await sim.Plugin.GetHealthAsync(Token)).Audience);

        Assert.Equal("invalid_windows", (await Assert.ThrowsAsync<AzuraCastException>(
            () => sim.Plugin.GetAudienceAsync([day, day], Token))).Code);
        sim.Station.Write(s => s.Audience.Settings = new("no_ip", 60));
        Assert.Equal("audience_disabled", (await Assert.ThrowsAsync<AzuraCastException>(
            () => sim.Plugin.GetAudienceAsync([day], Token))).Code);
    }

    private static DateTimeOffset Utc(int month, int day, int hour) => new(2026, month, day, hour, 0, 0, TimeSpan.Zero);

    private sealed class Test : IAsyncDisposable
    {
        private readonly JobTestHost _host;
        private readonly Guid _station;
        private readonly Guid _user;

        private Test(JobTestHost host, FakePlugin plugin, Guid station, Guid user) =>
            (_host, Plugin, _station, _user) = (host, plugin, station, user);

        public FakePlugin Plugin { get; }

        public ManualTime Time => _host.Time;

        public static async Task<Test> StartAsync(DateTimeOffset? since)
        {
            var plugin = new FakePlugin { Since = since };
            var host = await JobTestHost.StartAsync(
                configure: services => services.AddSingleton<IAzuraCastPluginClient>(plugin));
            var station = new Station { Name = "Radio", TimeZone = "Europe/Paris", Language = "fr" };
            var user = new AppUser { StationId = station.Id, Email = "a@radio.test", Name = "a" };
            await host.WithDbAsync(async db =>
            {
                db.Stations.Add(station);
                db.Users.Add(user);
                await db.SaveChangesAsync(Token);
            });
            return new(host, plugin, station.Id, user.Id);
        }

        public Task CollectAsync() => _host.WithScopeAsync(async services =>
        {
            await services.GetRequiredKeyedService<IJobHandler>(ListenerStatsCollector.Type)
                .HandleAsync(new Job { Type = ListenerStatsCollector.Type, Payload = "{}" }, Token);
            return 0;
        });

        public async Task<List<ListenerStatPeriod>> PeriodsAsync(string? span = null, Guid? show = null)
        {
            List<ListenerStatPeriod> found = [];
            await _host.WithDbAsync(async db => found = await db.ListenerStatPeriods.AsNoTracking()
                .Include(p => p.Lines)
                .Where(p => p.ShowId == show && (span == null || p.Span == span))
                .OrderBy(p => p.StartsOn)
                .ToListAsync(Token));
            return found;
        }

        /// <summary>Une heure de relevés.</summary>
        public Task SampleAsync(DateTimeOffset from, int listeners) => SaveAsync(db =>
            db.ListenerSamples.AddRange(Enumerable.Range(0, 120).Select(i => new ListenerSample
            {
                StationId = _station,
                At = from.AddSeconds(30 * i),
                Listeners = listeners,
                IsLive = false,
                IsRecorderListening = true,
            })));

        public async Task<Guid> AddShowAsync(string name, string kind)
        {
            var show = new Show { StationId = _station, Name = name, Kind = kind };
            await SaveAsync(db => db.Shows.Add(show));
            return show.Id;
        }

        /// <summary>Une heure par semaine, publiée bien avant.</summary>
        public Task PublishAsync(Guid show, DayOfWeek day, int hour) => SaveAsync(db =>
        {
            var version = new ScheduleVersion
            {
                StationId = _station,
                AuthorId = _user,
                Status = ScheduleStatus.Published,
                Number = 1,
                PublishedAt = Utc(1, 1, 0),
            };
            version.Slots.Add(new()
            {
                StationId = _station,
                Key = Guid.CreateVersion7(),
                Day = day,
                Time = new(hour, 0),
                DurationMinutes = 60,
                Kind = ScheduleKind.Live,
                ShowId = show,
            });
            db.ScheduleVersions.Add(version);
        });

        public Task AirAsync(Guid show, DateTimeOffset at, int seconds) => SaveAsync(db =>
        {
            var asset = new AudioAsset { StationId = _station, OwnerId = _user, ShowId = show, Kind = AudioKind.Segment, Title = "Son" };
            var item = new PlayoutItem
            {
                StationId = _station,
                Source = PlayoutSource.Segment,
                Label = "Son",
                DueAt = at,
                WindowEnd = at.AddMinutes(10),
                Mode = PlayoutMode.Soft,
                Priority = PlayoutRules.PriorityOf(PlayoutSource.Segment, PlayoutMode.Soft)!.Value,
            };
            db.AudioAssets.Add(asset);
            db.PlayoutItems.Add(item);
            db.Segments.Add(new()
            {
                StationId = _station,
                ShowId = show,
                AuthorId = _user,
                SubmittedById = _user,
                AudioAssetId = asset.Id,
                Title = "Son",
                DueAt = at,
                WindowEnd = at.AddMinutes(10),
                Mode = PlayoutMode.Soft,
                Status = SegmentStatus.Scheduled,
                PlayoutItemId = item.Id,
            });
            db.Plays.Add(new()
            {
                StationId = _station,
                EventId = "h24:" + at.ToUnixTimeSeconds(),
                Origin = PlayOrigin.H24,
                StartedAt = at,
                EndedAt = at.AddSeconds(seconds),
                PlanItemId = item.Id,
            });
        });

        public ValueTask DisposeAsync() => _host.DisposeAsync();

        private Task SaveAsync(Action<PortalDbContext> action) => _host.WithDbAsync(async db =>
        {
            action(db);
            await db.SaveChangesAsync(Token);
        });
    }

    /// <summary>Toujours la même audience, et la liste de ce qui a été demandé.</summary>
    private sealed class FakePlugin : IAzuraCastPluginClient
    {
        public PluginAudienceSettings Settings { get; set; } = new(PluginAudienceSettings.All, 60);

        public DateTimeOffset? Since { get; set; }

        public Exception? Failure { get; set; }

        public List<IReadOnlyList<AudienceWindow>> Calls { get; } = [];

        public Task<PluginHealth> GetHealthAsync(CancellationToken cancellationToken) =>
            Failure is null
                ? Task.FromResult(new PluginHealth("0.8.0", "0.24.3", 0, [], Audience: Settings))
                : Task.FromException<PluginHealth>(Failure);

        public Task<PluginAudience> GetAudienceAsync(
            IReadOnlyList<AudienceWindow> windows, CancellationToken cancellationToken)
        {
            Calls.Add(windows);
            return Task.FromResult(new PluginAudience(
                Settings.KeepDays,
                Since,
                new(5, 8, 3600),
                new(1, 1, 60),
                [
                    new("country", null, null, "FR", 4, 7, 3000),
                    new("country", null, null, "", 1, 1, 600),
                    new("city", "FR", "Normandy", "Caen", 4, 7, 3000),
                    new("bot", null, null, "Googlebot (Search bot)", 1, 1, 60),
                ]));
        }

        public Task PutPlanAsync(BroadcastPlan plan, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task PutItemAsync(PlanItem item, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task DeleteItemAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<PluginQueue> GetQueueAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<PlayPage> GetPlaysAsync(string? after, int limit, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
