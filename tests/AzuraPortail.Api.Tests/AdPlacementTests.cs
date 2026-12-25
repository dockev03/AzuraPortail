using System.Net;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Playout;
using AzuraPortail.Infrastructure.Ads;
using AzuraPortail.Infrastructure.Jobs;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static AzuraPortail.Api.Tests.AdTests;

namespace AzuraPortail.Api.Tests;

/// <summary>Placement automatique (PUB-04) : occurrences, gel, retraits et déclenchement.</summary>
public sealed class AdPlacementTests
{
    private const int Every = 0b111_1111;

    /// <summary>Mercredi 10 juin 2026, 14h à Paris.</summary>
    private static readonly DateTimeOffset Now = new(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);

    private static readonly DateOnly Today = new(2026, 6, 10);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_approved_campaign_is_placed_and_explained_through_the_api()
    {
        await using var host = await PortalHost.StartAsync();
        var (sales, manager) = await TeamAsync(host);
        var jingle = await AdBreakTests.JingleAsync(manager);
        await host.RunJobsAsync();
        await IdAsync(await manager.PostAsync("/api/ad-breaks", AdBreakTests.Screen(jingle, "08:00")));
        var advertiser = await IdAsync(await sales.PostAsync("/api/advertisers", new { name = "Fournil", sector = "other" }));
        // Lundi et vendredi matin, du 10 au 30 juin : 6 écrans pour 60 passages.
        var id = await IdAsync(await sales.PostAsync("/api/campaigns", AdBreakTests.Campaign(advertiser)));
        await DepositSpotAsync(sales, id, await ToneAsync());
        await host.RunJobsAsync();
        Assert.Equal(JsonValueKind.Null,
            (await sales.JsonAsync($"/api/campaigns/{id}")).GetProperty("placement").ValueKind);

        var spot = await SpotAsync(sales, id);
        await manager.PostAsync($"/api/campaigns/{id}/spots/{spot.GetProperty("id").GetGuid()}/approve",
            new { versionId = spot.GetProperty("versionId").GetGuid() });
        await manager.PostAsync($"/api/campaigns/{id}/approve", new { revision = 1 });
        Assert.True((await PlacementAsync(sales, id)).GetProperty("isPending").GetBoolean());
        await host.RunJobsAsync();

        var placement = await PlacementAsync(sales, id);
        Assert.False(placement.GetProperty("isPending").GetBoolean());
        Assert.All(["aired", "missed", "awaiting"], (string name) => Assert.Equal(0, placement.GetProperty(name).GetInt32()));
        Assert.Equal(6, placement.GetProperty("upcoming").GetInt32());
        Assert.Equal(54, placement.GetProperty("missing").GetInt32());
        Assert.Equal("2026-07-07", placement.GetProperty("until").GetString());
        Assert.Equal(6, placement.GetProperty("reasons").GetProperty("used").GetInt32());

        var friday = await sales.JsonAsync("/api/ad-breaks/plan?date=2026-06-12");
        var screen = Assert.Single(friday.GetProperty("breaks").EnumerateArray());
        var placed = Assert.Single(screen.GetProperty("spots").EnumerateArray());
        Assert.Equal("Fournil", placed.GetProperty("advertiser").GetString());
        Assert.Equal("planned", placed.GetProperty("status").GetString());
        Assert.True(screen.GetProperty("filledMs").GetInt32() > placed.GetProperty("durationMs").GetInt32());
        // Sans spot, l'écran n'est pas diffusé : pas même ses jingles.
        var empty = Assert.Single((await sales.JsonAsync("/api/ad-breaks/plan?date=2026-06-11"))
            .GetProperty("breaks").EnumerateArray());
        Assert.Equal(0, empty.GetProperty("filledMs").GetInt32());

        var show = await host.AddShowAsync("Matinale");
        await host.AddUserAsync("animateur@example.test", otp: false, new Grant(Role.Host, show));
        var animator = await host.SignInAsync("animateur@example.test");
        Assert.Equal(HttpStatusCode.Forbidden, (await animator.GetAsync("/api/ad-breaks/plan")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client().GetAsync("/api/ad-breaks/plan")).StatusCode);
    }

    [Fact]
    public async Task Running_again_writes_nothing()
    {
        await using var world = await World.StartAsync();
        await world.ScreenAsync("08:00");
        await world.ScreenAsync("18:00");
        await world.CampaignAsync(airings: 40);
        await world.CampaignAsync(airings: 200, sector: "health");
        await world.RunAsync();
        var before = await world.StateAsync();
        Assert.NotEmpty(before);

        world.Host.Time.Now += TimeSpan.FromSeconds(30);
        await world.RequestAsync();
        await world.RunAsync();
        Assert.Equal(before, await world.StateAsync());
    }

    [Fact]
    public async Task A_screen_less_than_30_minutes_away_is_frozen()
    {
        await using var world = await World.StartAsync();
        var early = await world.ScreenAsync("14:29");
        var limit = await world.ScreenAsync("14:30");
        var later = await world.ScreenAsync("14:31");
        await world.CampaignAsync(airings: 3, end: Today);
        await world.RunAsync();

        Assert.Empty(await world.SpotsAsync(early));
        Assert.Single(await world.SpotsAsync(limit));
        Assert.Single(await world.SpotsAsync(later));
        var shortfall = Assert.Single(await world.ReadAsync(db => db.AdShortfalls.ToListAsync(Token)));
        Assert.Equal(1, shortfall.Missing);
    }

    [Fact]
    public async Task A_frozen_screen_only_loses_what_may_no_longer_air()
    {
        await using var world = await World.StartAsync();
        var soon = await world.ScreenAsync("14:40");
        var evening = await world.ScreenAsync("20:00");
        var paused = await world.CampaignAsync(airings: 2, end: Today);
        var kept = await world.CampaignAsync(airings: 2, end: Today);
        await world.RunAsync();
        Assert.Equal(2, (await world.SpotsAsync(soon)).Count);

        world.Host.Time.Now = Now.AddMinutes(20);
        await world.CampaignAsync(airings: 2, end: Today, priority: 5);
        await world.ChangeAsync<Campaign>(paused, c => c.Status = CampaignStatus.Paused);
        // Déplacer l'écran type ne touche pas l'écran gelé.
        await world.ChangeAsync<AdBreakTemplate>(soon, t => t.Time = new TimeOnly(22, 0));
        await world.RunAsync();

        var frozen = await world.SpotsAsync(soon);
        Assert.Equal(2, frozen.Count);
        Assert.Equal(AdPlacementStatus.Cancelled, frozen.Single(p => p.CampaignId == paused).Status);
        Assert.Equal(AdPlacementStatus.Planned, frozen.Single(p => p.CampaignId == kept).Status);
        Assert.Equal(Now.AddMinutes(40), (await world.BreakAsync(soon)).DueAt);
        // L'écran du soir, pas encore gelé, est refait : la pause n'y laisse aucune trace.
        var free = await world.SpotsAsync(evening);
        Assert.Equal(2, free.Count);
        Assert.DoesNotContain(free, p => p.CampaignId == paused);
        // Le lendemain suit la nouvelle heure.
        Assert.Equal(Now.AddDays(1).AddHours(8), (await world.BreakAsync(soon, Today.AddDays(1))).DueAt);
    }

    [Fact]
    public async Task Past_airings_count_and_past_screens_are_never_rewritten()
    {
        await using var world = await World.StartAsync();
        var screen = await world.ScreenAsync("15:00");
        var id = await world.CampaignAsync(airings: 3, end: Today.AddDays(9));
        await world.RunAsync();
        world.Host.Time.Now = Now.AddDays(4);
        await world.RequestAsync();
        await world.RunAsync();
        var all = await world.ReadAsync(db => db.AdPlacements.Where(p => p.CampaignId == id).CountAsync(Token));
        Assert.Equal(3, all);

        await world.ChangeAsync<AdBreakTemplate>(screen, t => t.IsActive = false);
        await world.RunAsync();
        var left = await world.ReadAsync(db => db.AdBreaks.Select(b => b.DueAt).ToListAsync(Token));
        Assert.Equal(4, left.Count);
        Assert.All(left, due => Assert.True(due < world.Host.Time.Now));
    }

    [Fact]
    public async Task Screens_pushed_together_by_the_time_change_do_not_overlap()
    {
        // Le 29 mars, 2h15 et 2h45 n'existent pas : les deux écrans tomberaient à 3h.
        await using var world = await World.StartAsync(new(2026, 3, 27, 12, 0, 0, TimeSpan.Zero));
        var first = await world.ScreenAsync("02:15");
        var second = await world.ScreenAsync("02:45");
        await world.CampaignAsync(airings: 10, start: new(2026, 3, 28), end: new(2026, 3, 30));
        await world.RunAsync();

        var spring = new DateOnly(2026, 3, 29);
        Assert.Equal(new(2026, 3, 29, 1, 0, 0, TimeSpan.Zero), (await world.BreakAsync(first, spring)).DueAt);
        Assert.Null((await world.BreakAsync(first, spring)).Issue);
        Assert.Equal(PlacementReason.Overlap, (await world.BreakAsync(second, spring)).Issue);
        Assert.Empty((await world.BreakAsync(second, spring)).Placements);
        Assert.Null((await world.BreakAsync(second, spring.AddDays(1))).Issue);
        Assert.Contains("overlap", Assert.Single(
            await world.ReadAsync(db => db.AdShortfalls.ToListAsync(Token))).Reasons, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_repeated_hour_gives_a_single_screen()
    {
        await using var world = await World.StartAsync(new(2026, 10, 24, 12, 0, 0, TimeSpan.Zero));
        var screen = await world.ScreenAsync("02:30");
        await world.CampaignAsync(airings: 1, start: new(2026, 10, 25), end: new(2026, 10, 25));
        await world.RunAsync();
        var autumn = await world.BreakAsync(screen, new(2026, 10, 25));
        Assert.Equal(new(2026, 10, 25, 0, 30, 0, TimeSpan.Zero), autumn.DueAt);
        Assert.Single(autumn.Placements);
    }

    [Fact]
    public async Task Every_change_that_matters_asks_for_a_new_placement()
    {
        await using var world = await World.StartAsync();
        var screen = await world.ScreenAsync("08:00");
        var campaign = await world.CampaignAsync(airings: 5);
        var (advertiser, spot, sound) = await world.ReadAsync(async db =>
        {
            var found = await db.Spots.SingleAsync(s => s.CampaignId == campaign, Token);
            return ((await db.Campaigns.SingleAsync(c => c.Id == campaign, Token)).AdvertiserId, found.Id,
                found.AudioAssetId);
        });
        await world.RunAsync();

        async Task AsksAsync(string what, Func<Task> change, bool expected = true)
        {
            await change();
            Assert.True(expected == await world.IsPendingAsync(), what);
            await world.RunAsync();
            Assert.False(await world.IsPendingAsync(), what);
        }

        await AsksAsync("campagne", () => world.ChangeAsync<Campaign>(campaign, c => c.Priority = 5));
        await AsksAsync("secteur", () => world.ChangeAsync<Advertiser>(advertiser, a => a.Sector = "health"));
        await AsksAsync("spot", () => world.ChangeAsync<Spot>(spot, s => s.Weight = 2));
        await AsksAsync("écran", () => world.ChangeAsync<AdBreakTemplate>(screen, t => t.MaxSeconds = 90));
        await AsksAsync("jingle", () => world.ChangeAsync<AudioAsset>(world.Jingle, a => a.DurationMs = 5000));
        await AsksAsync("son du spot", () => world.ChangeAsync<AudioAsset>(sound, a => a.DeletedAt = Now));
        await AsksAsync("fuseau", () => world.ChangeAsync<Station>(world.StationId, s => s.TimeZone = "Indian/Reunion"));
        await AsksAsync("règle", () => world.WriteAsync(db => db.AdSectorRules.Add(
            new AdSectorRule { StationId = world.StationId, Sector = "health" })));
        await AsksAsync("contact", () => world.ChangeAsync<Advertiser>(advertiser, a => a.Contact = "x"), expected: false);
        await AsksAsync("nom de la station",
            () => world.ChangeAsync<Station>(world.StationId, s => s.Name = "Autre"), expected: false);
    }

    [Fact]
    public async Task A_change_made_while_a_placement_waits_is_not_lost()
    {
        await using var world = await World.StartAsync();
        var screen = await world.ScreenAsync("20:00");
        var id = await world.CampaignAsync(airings: 1, end: Today);
        await world.RunAsync();
        Assert.Single(await world.SpotsAsync(screen));

        // Un autre calcul tient le verrou ; la pause arrive pendant ce temps.
        Task running = Task.CompletedTask;
        await world.Host.WithDbAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(Token);
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext('ad_place'))", Token);
            await world.RequestAsync();
            running = world.RunAsync();
            await world.ChangeAsync<Campaign>(id, c => c.Status = CampaignStatus.Paused);
            await transaction.CommitAsync(Token);
        });
        await running;
        await world.RunAsync();
        Assert.Empty(await world.SpotsAsync(screen));
        Assert.False(await world.IsPendingAsync());
    }

    [Fact]
    public async Task A_manual_spot_stays_and_a_removal_is_not_undone()
    {
        await using var world = await World.StartAsync();
        var noon = await world.ScreenAsync("18:00");
        var evening = await world.ScreenAsync("20:00");
        var id = await world.CampaignAsync(airings: 1, end: Today);
        await world.RunAsync();
        var manager = await world.ManagerAsync();
        var auto = (await world.SpotsAsync(noon)).Count == 1 ? noon : evening;
        var other = auto == noon ? evening : noon;

        // Le seul passage commandé est à l'automate : à la main, il change d'écran.
        Assert.Equal(HttpStatusCode.NoContent, (await world.PlaceAsync(manager, other, id)).StatusCode);
        Assert.NotNull(Assert.Single(await world.SpotsAsync(other)).ManualAt);
        Assert.Empty(await world.SpotsAsync(auto));
        await world.CampaignAsync(airings: 2, end: Today, priority: 5);
        await world.RunAsync();
        Assert.Contains(await world.SpotsAsync(other), p => p.CampaignId == id && p.ManualAt != null);
        var plan = await manager.JsonAsync("/api/ad-breaks/plan");
        Assert.Contains(plan.GetProperty("breaks").EnumerateArray().SelectMany(b => b.GetProperty("spots").EnumerateArray()),
            spot => spot.GetProperty("isManual").GetBoolean());

        // Retiré : la campagne va ailleurs, et ne revient pas là.
        Assert.Equal(HttpStatusCode.NoContent, (await world.RemoveAsync(manager, other, id)).StatusCode);
        await world.RequestAsync();
        await world.RunAsync();
        var gone = (await world.SpotsAsync(other)).Single(p => p.CampaignId == id);
        Assert.Equal(AdPlacementStatus.Excluded, gone.Status);
        Assert.Null(gone.ManualAt);
        Assert.Contains(await world.SpotsAsync(auto), p => p.CampaignId == id && p.Status == AdPlacementStatus.Planned);

        // Seul un placement à la main l'y ramène.
        Assert.Equal(HttpStatusCode.NoContent, (await world.PlaceAsync(manager, other, id)).StatusCode);
        Assert.Contains(await world.SpotsAsync(other), p => p.CampaignId == id && p.Status == AdPlacementStatus.Planned);
        Assert.Equal(["ad_break.spot_excluded", "ad_break.spot_placed", "ad_break.spot_placed"],
            (await world.ReadAsync(db => db.AuditEntries.Where(a => a.Action.StartsWith("ad_break.spot"))
                .Select(a => a.Action).ToListAsync(Token))).Order());
    }

    [Fact]
    public async Task A_refused_manual_spot_writes_nothing()
    {
        await using var world = await World.StartAsync();
        var screen = await world.ScreenAsync("20:00");
        var first = await world.CampaignAsync(airings: 1, sector: "health", end: Today);
        var rival = await world.CampaignAsync(airings: 1, sector: "health", end: Today);
        await world.RunAsync();
        var manager = await world.ManagerAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await world.PlaceAsync(manager, screen, first)).StatusCode);
        var before = await world.StateAsync();

        var candidates = await manager.JsonAsync(
            $"/api/ad-breaks/occurrences/{(await world.BreakAsync(screen)).Id}/candidates");
        Assert.Equal(["competitor"], candidates.EnumerateArray()
            .Where(c => c.GetProperty("campaignId").GetGuid() == rival)
            .Select(c => c.GetProperty("reason").GetString()));
        var refused = await world.PlaceAsync(manager, screen, rival);

        Assert.Equal("placement_competitor", await PortalClient.CodeAsync(refused));
        Assert.Equal(before, await world.StateAsync());
        var sales = await world.Host.SignInAsync("commercial@example.test");
        Assert.Equal(HttpStatusCode.Forbidden, (await world.PlaceAsync(sales, screen, rival)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await world.RemoveAsync(sales, screen, first)).StatusCode);
    }

    [Fact]
    public async Task A_frozen_screen_takes_no_manual_change()
    {
        await using var world = await World.StartAsync();
        var soon = await world.ScreenAsync("14:45");
        var limit = await world.ScreenAsync("15:00");
        var id = await world.CampaignAsync(airings: 2, end: Today);
        await world.RunAsync();
        var manager = await world.ManagerAsync();
        world.Host.Time.Now = Now.AddMinutes(30).AddSeconds(-2); // Chaque saisie avance d'une seconde.

        Assert.Equal("ad_break_frozen", await PortalClient.CodeAsync(await world.PlaceAsync(manager, soon, id)));
        Assert.Equal("ad_break_frozen", await PortalClient.CodeAsync(await world.RemoveAsync(manager, soon, id)));
        Assert.Equal(HttpStatusCode.NoContent, (await world.PlaceAsync(manager, limit, id)).StatusCode);
    }

    [Fact]
    public async Task A_mute_studio_keeps_the_screens_it_holds()
    {
        await using var world = await World.StartAsync();
        var screen = await world.ScreenAsync("16:00");
        var id = await world.CampaignAsync(airings: 1, end: Today);
        await world.RunAsync();
        var manager = await world.ManagerAsync();
        await world.ItemAsync(screen, PlayoutStatus.Planned, held: true);

        Assert.Equal("ad_break_frozen", await PortalClient.CodeAsync(await world.RemoveAsync(manager, screen, id)));
    }

    [Fact]
    public async Task A_manual_spot_that_loses_its_right_to_air_is_withdrawn_for_good()
    {
        await using var world = await World.StartAsync();
        var screen = await world.ScreenAsync("20:00");
        var id = await world.CampaignAsync(airings: 1, end: Today);
        await world.RunAsync();
        Assert.Equal(HttpStatusCode.NoContent,
            (await world.PlaceAsync(await world.ManagerAsync(), screen, id)).StatusCode);

        await world.ChangeAsync<Campaign>(id, c => c.Status = CampaignStatus.Paused);
        await world.RunAsync();
        await world.RequestAsync();
        await world.RunAsync();
        var withdrawn = Assert.Single(await world.SpotsAsync(screen));
        Assert.Equal(AdPlacementStatus.Cancelled, withdrawn.Status);
        Assert.NotNull(withdrawn.ManualAt);

        // La campagne reprend : l'automate peut la remettre, mais ce n'est plus un placement à la main.
        await world.ChangeAsync<Campaign>(id, c => c.Status = CampaignStatus.Approved);
        await world.RunAsync();
        var back = Assert.Single(await world.SpotsAsync(screen));
        Assert.Equal(AdPlacementStatus.Planned, back.Status);
        Assert.Null(back.ManualAt);
    }

    [Fact]
    public async Task A_manual_spot_makes_good_a_missed_airing_and_an_excluded_one_is_never_judged()
    {
        await using var world = await World.StartAsync();
        var early = await world.ScreenAsync("16:00");
        var late = await world.ScreenAsync("20:00");
        // Quatre passages pour quatre écrans : les deux campagnes sont partout.
        var id = await world.CampaignAsync(airings: 4, end: Today.AddDays(1));
        var gone = await world.CampaignAsync(airings: 4, end: Today.AddDays(1));
        await world.RunAsync();
        var manager = await world.ManagerAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await world.RemoveAsync(manager, early, gone)).StatusCode);
        var first = (await world.SpotsAsync(early)).Single(p => p.CampaignId == id);

        world.Host.Time.Now = Now.AddHours(3);
        await world.ItemAsync(early, PlayoutStatus.Missed, held: false);
        await world.SettleAsync();
        Assert.Equal(AdPlacementStatus.Missed, (await world.SpotsAsync(early)).Single(p => p.CampaignId == id).Status);
        Assert.Equal(AdPlacementStatus.Excluded,
            (await world.SpotsAsync(early)).Single(p => p.CampaignId == gone).Status);

        manager = await world.ManagerAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await world.PlaceAsync(manager, late, id)).StatusCode);
        Assert.Equal(first.Id, (await world.SpotsAsync(late)).Single(p => p.CampaignId == id).MakesGoodId);
    }

    private static async Task<JsonElement> PlacementAsync(PortalClient client, Guid campaign) =>
        (await client.JsonAsync($"/api/campaigns/{campaign}")).GetProperty("placement");

    /// <summary>Une station avec un jingle prêt, remplie en base : seul le placement est à l'essai.</summary>
    private sealed class World(PortalHost host) : IAsyncDisposable
    {
        private int _count;
        private Guid _userId;

        public PortalHost Host => host;

        public Guid StationId { get; private set; }

        public Guid Jingle { get; private set; }

        public static async Task<World> StartAsync(DateTimeOffset? now = null)
        {
            var world = new World(await PortalHost.StartAsync());
            world._userId = await world.Host.AddUserAsync(
                "commercial@example.test", otp: false, new Grant(Role.Sales, null));
            world.Host.Time.Now = now ?? Now;
            world.StationId = await world.ReadAsync(db => db.Stations.Select(s => s.Id).SingleAsync(Token));
            world.Jingle = (await world.SoundAsync(AudioKind.Jingle, 3000)).Asset;
            return world;
        }

        private bool _hasManager;

        public async Task<PortalClient> ManagerAsync()
        {
            if (!_hasManager)
            {
                await host.AddUserAsync("resp@example.test", otp: true, new Grant(Role.StationManager, null));
                _hasManager = true;
            }

            return await host.SignInAsync("resp@example.test");
        }

        public async Task<HttpResponseMessage> PlaceAsync(PortalClient client, Guid screen, Guid campaign)
        {
            host.Time.Now += TimeSpan.FromSeconds(1); // Deux saisies n'ont jamais la même heure.
            var spotId = await ReadAsync(db => db.Spots.Where(s => s.CampaignId == campaign).Select(s => s.Id)
                .SingleAsync(Token));
            return await client.PostAsync(
                $"/api/ad-breaks/occurrences/{(await BreakAsync(screen)).Id}/spots", new { spotId });
        }

        public async Task<HttpResponseMessage> RemoveAsync(PortalClient client, Guid screen, Guid campaign) =>
            await client.DeleteAsync($"/api/ad-breaks/occurrences/{(await BreakAsync(screen)).Id}/spots/{campaign}");

        /// <summary>L'élément du plan de l'écran du jour, comme l'envoi l'aurait laissé.</summary>
        public async Task ItemAsync(Guid screen, string status, bool held)
        {
            var saved = await BreakAsync(screen);
            var item = new PlayoutItem
            {
                StationId = StationId,
                Source = PlayoutSource.AdBreak,
                Label = saved.Name,
                DueAt = saved.DueAt,
                WindowEnd = saved.WindowEnd,
                Mode = saved.Mode,
                Priority = 1,
                Status = status,
                StudioHeldAt = held ? host.Time.Now : null,
                SettledAt = status == PlayoutStatus.Missed ? host.Time.Now : null,
            };
            await WriteAsync(db => db.PlayoutItems.Add(item));
            await ChangeAsync<AdBreak>(saved.Id, b => b.PlayoutItemId = item.Id);
        }

        public async Task SettleAsync()
        {
            await WriteAsync(db => db.Jobs.Add(new Job
            {
                Type = SettleAds.Type,
                Payload = "{}",
                RunAt = host.Time.Now,
                MaxAttempts = 1,
            }));
            await RunAsync();
        }

        public async Task<Guid> ScreenAsync(string time)
        {
            var screen = new AdBreakTemplate
            {
                StationId = StationId,
                Name = $"Écran {time}",
                Days = Every,
                Time = TimeOnly.ParseExact(time, "HH:mm"),
                Mode = "soft",
                ToleranceMinutes = 5,
                MaxSeconds = 60,
                OpeningJingleId = Jingle,
                ClosingJingleId = Jingle,
            };
            await WriteAsync(db => db.AdBreakTemplates.Add(screen));
            return screen.Id;
        }

        /// <summary>Campagne validée, un spot validé de 20 s.</summary>
        public async Task<Guid> CampaignAsync(
            int airings, string sector = "other", int priority = 3, DateOnly? start = null, DateOnly? end = null)
        {
            var id = Guid.Empty;
            var name = $"Campagne {++_count}";
            var (asset, version) = await SoundAsync(AudioKind.Spot, 20_000);
            await WriteAsync(db =>
            {
                var advertiser = new Advertiser { StationId = StationId, Name = name, Sector = sector };
                var campaign = new Campaign
                {
                    StationId = StationId,
                    AdvertiserId = advertiser.Id,
                    Name = name,
                    StartDate = start ?? Today,
                    EndDate = end ?? Today.AddDays(27),
                    PlannedAirings = airings,
                    Priority = priority,
                    Status = CampaignStatus.Approved,
                    ApprovedAt = Now,
                    CreatedById = _userId,
                    SubmittedById = _userId,
                };
                db.Add(advertiser);
                db.Add(campaign);
                db.Add(new CampaignWindow
                {
                    CampaignId = campaign.Id,
                    Days = Every,
                    Start = TimeOnly.MinValue,
                    End = TimeOnly.MinValue,
                    Weight = 1,
                });
                db.Add(new Spot
                {
                    StationId = StationId,
                    CampaignId = campaign.Id,
                    AudioAssetId = asset,
                    Status = SpotStatus.Approved,
                    ApprovedVersionId = version,
                    SubmittedById = _userId,
                });
                id = campaign.Id;
            });
            await RequestAsync();
            return id;
        }

        private async Task<(Guid Asset, Guid Version)> SoundAsync(string kind, int durationMs)
        {
            var asset = new AudioAsset
            {
                StationId = StationId,
                OwnerId = _userId,
                Kind = kind,
                Title = kind,
                Status = AudioStatus.Ready,
            };
            var version = new AudioVersion
            {
                AssetId = asset.Id,
                Number = 1,
                Origin = AudioOrigin.Upload,
                FileId = Guid.NewGuid(),
                OriginalName = "a.wav",
                SizeBytes = 1,
                DurationMs = durationMs,
            };
            await host.WithDbAsync(async db =>
            {
                db.Add(asset);
                db.Add(version);
                await db.SaveChangesAsync(Token);
                asset.Retain(version);
                await db.SaveChangesAsync(Token);
            });
            return (asset.Id, version.Id);
        }

        public async Task WriteAsync(Action<Infrastructure.Persistence.PortalDbContext> write) =>
            await host.WithDbAsync(async db =>
            {
                write(db);
                await db.SaveChangesAsync(Token);
            });

        public Task ChangeAsync<T>(Guid id, Action<T> change)
            where T : Entity =>
            host.WithDbAsync(async db =>
            {
                change(await db.Set<T>().SingleAsync(e => e.Id == id, Token));
                await db.SaveChangesAsync(Token);
            });

        public async Task<T> ReadAsync<T>(Func<Infrastructure.Persistence.PortalDbContext, Task<T>> read)
        {
            T result = default!;
            await host.WithDbAsync(async db => result = await read(db));
            return result;
        }

        public Task RequestAsync() => WriteAsync(db => db.Jobs.Add(new Job
        {
            Type = PlaceAds.Type,
            Payload = "{}",
            RunAt = host.Time.Now,
            MaxAttempts = 1,
        }));

        public async Task RunAsync()
        {
            await host.RunJobsAsync();
            Assert.Empty(await ReadAsync(db => db.Jobs.Where(j => j.LastError != null)
                .Select(j => j.LastError).ToListAsync(Token)));
        }

        public Task<bool> IsPendingAsync() =>
            ReadAsync(db => db.Jobs.AnyAsync(j => j.Type == PlaceAds.Type && j.Status == JobStatus.Pending, Token));

        public Task<AdBreak> BreakAsync(Guid screen, DateOnly? date = null) => ReadAsync(db =>
            db.AdBreaks.Include(b => b.Placements)
                .SingleAsync(b => b.TemplateId == screen && b.Date == (date ?? Today), Token));

        public Task<List<AdPlacement>> SpotsAsync(Guid screen) => ReadAsync(db => db.AdPlacements
            .Where(p => db.AdBreaks.Any(b => b.Id == p.AdBreakId && b.TemplateId == screen && b.Date == Today))
            .ToListAsync(Token));

        public async Task<List<string>> StateAsync() => await ReadAsync(async db =>
        {
            var rows = new List<string>();
            rows.AddRange((await db.AdBreaks.OrderBy(b => b.Id).ToListAsync(Token)).Select(b => $"{b.Id} {b.UpdatedAt:O}"));
            rows.AddRange((await db.AdPlacements.OrderBy(p => p.Id).ToListAsync(Token)).Select(p => $"{p.Id} {p.UpdatedAt:O}"));
            rows.AddRange((await db.AdShortfalls.OrderBy(s => s.Id).ToListAsync(Token)).Select(s => $"{s.Id} {s.UpdatedAt:O}"));
            return rows;
        });

        public ValueTask DisposeAsync() => host.DisposeAsync();
    }
}
