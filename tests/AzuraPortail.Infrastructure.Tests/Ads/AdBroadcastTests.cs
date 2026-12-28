using System.Security.Cryptography;
using AzuraPortail.Core;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Accounts;
using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Notifications;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Plays;
using AzuraPortail.Infrastructure.Ads;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using AzuraPortail.Infrastructure.Plays;
using AzuraPortail.Infrastructure.Tests.AzuraCast;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests.Ads;

/// <summary>
/// Écrans de bout en bout contre le simulateur (PUB-06). Départ le mercredi 10 juin à 12:00 UTC, 14:00 à la station.
/// Jingles et spots de 30 s.
/// </summary>
public sealed partial class AdBroadcastTests
{
    private static readonly DateOnly Today = new(2026, 6, 10);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static DateTimeOffset At(int hour, int minute, int second = 0) =>
        new(2026, 6, 10, hour, minute, second, TimeSpan.Zero);

    [Fact]
    public async Task A_screen_airs_as_one_block_and_each_spot_is_proven()
    {
        await using var test = await Test.StartAsync();
        var screen = await test.ScreenAsync(new(14, 40));
        var first = await test.CampaignAsync(airings: 1);
        var second = await test.CampaignAsync(airings: 1);
        await test.PlaceAndSendAsync();

        var item = Assert.Single(await test.ItemsAsync());
        Assert.Equal((PlayoutSource.AdBreak, At(12, 40), At(12, 55)), (item.Source, item.DueAt, item.WindowEnd));
        Assert.Equal(PlayoutStatus.Synced, item.Status);
        var placements = (await test.BreakAsync(screen)).Placements.OrderBy(p => p.Position).ToList();
        Assert.Equal(
            [test.JingleVersion, placements[0].AudioVersionId, placements[1].AudioVersionId, test.JingleVersion],
            item.Media.Select(m => m.AudioVersionId));

        await test.PlayUntilAsync(At(12, 47));
        Assert.All((await test.BreakAsync(screen)).Placements, p =>
            Assert.Equal((AdPlacementStatus.Aired, 30_000), (p.Status, p.PlayedMs)));
        // L'écran du jour est passé : seul le passage diffusé compte encore.
        Assert.Equal(1, await test.CapacityAsync(first));
        // Diffusés : rien à replacer.
        await test.PlaceAndSendAsync();
        Assert.Equal(1, await test.CountAsync(first));
        Assert.Equal(1, await test.CountAsync(second));
        Assert.Single(await test.ItemsAsync());
    }

    [Fact]
    public async Task Sending_again_writes_nothing_and_an_empty_screen_is_never_sent()
    {
        await using var test = await Test.StartAsync();
        await test.ScreenAsync(new(14, 40));
        await test.PlaceAndSendAsync();
        Assert.Empty(await test.ItemsAsync());

        await test.CampaignAsync(airings: 1);
        await test.PlaceAndSendAsync();
        var before = Assert.Single(await test.ItemsAsync());
        var revision = await test.RevisionAsync();
        await test.HandleAsync(SendAdBreaks.Type);
        Assert.Equal(before.UpdatedAt, Assert.Single(await test.ItemsAsync()).UpdatedAt);
        Assert.Equal(revision, await test.RevisionAsync());
    }

    [Fact]
    public async Task A_campaign_paused_while_the_screen_waits_does_not_air()
    {
        await using var test = await Test.StartAsync();
        var screen = await test.ScreenAsync(new(14, 40));
        var kept = await test.CampaignAsync(airings: 1);
        var paused = await test.CampaignAsync(airings: 1);
        await test.PlaceAndSendAsync();

        test.Simulator.Station.Write(s => s.SetLive(true, "Studio")); // Le H24 n'a encore rien pris.
        test.SetNow(At(12, 42)); // L'heure est passée, le retard toléré court.
        await test.ChangeAsync<Campaign>(paused, c => c.Status = CampaignStatus.Paused);
        await test.HandleAsync(SendAdBreaks.Type); // Même si l'envoi passe avant le placement.
        Assert.Equal(3, Assert.Single(await test.ItemsAsync()).Media.Count);

        await test.PlaceAndSendAsync();
        var placements = (await test.BreakAsync(screen)).Placements;
        Assert.Equal(AdPlacementStatus.Cancelled, placements.Single(p => p.CampaignId == paused).Status);

        await test.ChangeAsync<Campaign>(kept, c => c.Status = CampaignStatus.Cancelled);
        await test.PlaceAndSendAsync();
        // Plus un seul spot : les jingles ne passent pas non plus.
        Assert.Equal(PlayoutStatus.Cancelled, Assert.Single(await test.ItemsAsync()).Status);
    }

    [Fact]
    public async Task Too_late_to_withdraw_a_spot_the_screen_is_locked_and_tells_the_truth()
    {
        await using var test = await Test.StartAsync();
        var screen = await test.ScreenAsync(new(14, 40));
        var evening = await test.ScreenAsync(new(20, 0));
        var id = await test.CampaignAsync(airings: 1, only: new(14, 0));
        await test.PlaceAndSendAsync();
        Assert.Single((await test.BreakAsync(screen)).Placements);

        await test.PlayUntilAsync(At(12, 43)); // Le jingle est à l'antenne.
        await test.WithDbAsync(db => db.Plays.ExecuteDeleteAsync(Token)); // Le portail ne le sait pas encore.
        await test.ChangeAsync<Campaign>(id, c => c.Status = CampaignStatus.Paused);
        await test.PlaceAndSendAsync();

        var locked = await test.BreakAsync(screen);
        Assert.NotNull(locked.LockedAt);
        Assert.Equal(AdPlacementStatus.Planned, Assert.Single(locked.Placements).Status);
        await test.PlaceAndSendAsync();
        Assert.Equal(AdPlacementStatus.Planned, Assert.Single((await test.BreakAsync(screen)).Placements).Status);
        Assert.Empty((await test.BreakAsync(evening)).Placements);
    }

    [Fact]
    public async Task A_screen_missed_during_a_live_is_placed_again()
    {
        await using var test = await Test.StartAsync();
        var screen = await test.ScreenAsync(new(14, 40));
        var evening = await test.ScreenAsync(new(20, 0));
        var id = await test.CampaignAsync(airings: 1, only: new(14, 0));
        await test.PlaceAndSendAsync();
        await test.WidenAsync(id);
        test.Simulator.Station.Write(s => s.SetLive(true, "Studio"));

        test.SetNow(At(13, 11));
        await test.SettleAsync();
        Assert.Equal(AdPlacementStatus.Planned, Assert.Single((await test.BreakAsync(screen)).Placements).Status);

        test.SetNow(At(13, 13)); // Fenêtre 12:55, quatre fois 30 s, 15 min de marge : jugé à 13:11:30.
        await test.SettleAsync();
        var missed = Assert.Single((await test.BreakAsync(screen)).Placements);
        Assert.Equal((AdPlacementStatus.Missed, 0), (missed.Status, missed.PlayedMs));

        Assert.True(await test.WithDbAsync(db => db.Jobs.AnyAsync(
            j => j.Type == PlaceAds.Type && j.Status == JobStatus.Pending, Token)));
        await test.PlaceAndSendAsync();
        Assert.Single((await test.BreakAsync(evening)).Placements);
        Assert.Equal(2, (await test.ItemsAsync()).Count);

        // Preuve arrivée ensuite : le passage compte, celui du soir n'a plus lieu d'être.
        test.SetNow(At(13, 20));
        await test.StudioPlayAsync(screen, missed.AudioVersionId!.Value, At(12, 45), 30);
        await test.SettleAsync();
        Assert.Equal(AdPlacementStatus.Aired, Assert.Single((await test.BreakAsync(screen)).Placements).Status);
        await test.PlaceAndSendAsync();
        Assert.Empty((await test.BreakAsync(evening)).Placements);
        Assert.Contains(await test.ItemsAsync(), i => i.Status == PlayoutStatus.Cancelled);
    }

    [Fact]
    public async Task A_replacement_makes_good_the_missed_airing_even_after_a_second_failure()
    {
        await using var test = await Test.StartAsync();
        var afternoon = await test.ScreenAsync(new(14, 40));
        var evening = await test.ScreenAsync(new(16, 0));
        var night = await test.ScreenAsync(new(20, 0));
        var id = await test.CampaignAsync(airings: 1, only: new(14, 0));
        await test.PlaceAndSendAsync();
        await test.WidenAsync(id);
        test.Simulator.Station.Write(s => s.SetLive(true, "Studio"));
        test.SetNow(At(13, 13));
        await test.SettleAsync();
        await test.PlaceAndSendAsync();
        var original = Assert.Single((await test.BreakAsync(afternoon)).Placements);
        Assert.Equal(original.Id, Assert.Single((await test.BreakAsync(evening)).Placements).MakesGoodId);

        // Le remplaçant est manqué à son tour : c'est toujours l'original qu'on rattrape, une seule fois.
        test.SetNow(At(14, 40));
        await test.SettleAsync();
        await test.PlaceAndSendAsync();
        Assert.Equal(AdPlacementStatus.Missed, Assert.Single((await test.BreakAsync(evening)).Placements).Status);
        var last = Assert.Single((await test.BreakAsync(night)).Placements);
        Assert.Equal(original.Id, last.MakesGoodId);
        Assert.Equal(AdPlacementStatus.Missed, Assert.Single((await test.BreakAsync(afternoon)).Placements).Status);

        await test.StudioPlayAsync(night, last.AudioVersionId!.Value, At(18, 1), 30);
        test.SetNow(At(19, 0));
        await test.SettleAsync();
        Assert.Equal(AdPlacementStatus.MadeGood, Assert.Single((await test.BreakAsync(afternoon)).Placements).Status);
        await test.PlaceAndSendAsync();
        Assert.Equal(3, await test.CountAsync(id));
        Assert.Empty(await test.NoticesAsync("ad.unreplaced"));
    }

    [Fact]
    public async Task The_salesperson_is_told_once_when_nothing_can_replace_a_missed_airing()
    {
        await using var test = await Test.StartAsync();
        await test.ScreenAsync(new(14, 40));
        await test.CampaignAsync(airings: 1); // Un seul jour, un seul écran.
        await test.PlaceAndSendAsync();
        test.Simulator.Station.Write(s => s.SetLive(true, "Studio"));
        test.SetNow(At(13, 13));
        await test.SettleAsync();
        await test.PlaceAndSendAsync();
        await test.PlaceAndSendAsync();
        var notice = Assert.Single(await test.NoticesAsync("ad.unreplaced"));
        Assert.Contains("10/06/2026", notice.Data, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_last_day_judged_after_the_end_of_the_campaign_still_alerts()
    {
        await using var test = await Test.StartAsync();
        await test.ScreenAsync(new(23, 50));
        await test.CampaignAsync(airings: 1);
        await test.PlaceAndSendAsync();
        test.Simulator.Station.Write(s => s.SetLive(true, "Studio"));
        test.SetNow(At(23, 0)); // 1h le lendemain à la station.
        await test.SettleAsync();
        await test.PlaceAndSendAsync();
        await test.PlaceAndSendAsync();
        Assert.Single(await test.NoticesAsync("ad.unreplaced"));
    }

    [Fact]
    public async Task A_screen_never_sent_is_missed()
    {
        await using var test = await Test.StartAsync();
        var screen = await test.ScreenAsync(new(14, 40));
        await test.CampaignAsync(airings: 1);
        test.Simulator.Failure.Status = 503;
        await test.PlaceAndSendAsync();
        Assert.Empty(await test.ItemsAsync());

        test.SetNow(At(13, 10)); // 15 min exactement après la fenêtre.
        await test.SettleAsync();
        Assert.Equal(AdPlacementStatus.Planned, Assert.Single((await test.BreakAsync(screen)).Placements).Status);
        test.SetNow(At(13, 10, 1));
        await test.SettleAsync();
        Assert.Equal(AdPlacementStatus.Missed, Assert.Single((await test.BreakAsync(screen)).Placements).Status);
    }

    [Fact]
    public async Task A_spot_cut_too_short_does_not_count_and_the_threshold_can_be_changed()
    {
        await using var test = await Test.StartAsync();
        var screen = await test.ScreenAsync(new(14, 40));
        await test.CampaignAsync(airings: 1);
        await test.PlaceAndSendAsync();
        test.Simulator.Station.Write(s => s.SetLive(true, "Studio"));
        var version = Assert.Single((await test.BreakAsync(screen)).Placements).AudioVersionId!.Value;
        await test.StudioPlayAsync(screen, version, At(12, 42), 27); // 27 s + 1 s d'arrondi : 93 %.
        test.SetNow(At(13, 13));
        await test.SettleAsync();
        var placement = Assert.Single((await test.BreakAsync(screen)).Placements);
        Assert.Equal((AdPlacementStatus.Missed, 27_000), (placement.Status, placement.PlayedMs));

        // Le nouveau seuil ne vaut que pour les jugements suivants.
        await test.WithDbAsync(async db =>
        {
            (await db.Stations.SingleAsync(Token)).AdMinAiredPercent = 90;
            return await db.SaveChangesAsync(Token);
        });
        await test.SettleAsync();
        Assert.Equal(AdPlacementStatus.Missed, Assert.Single((await test.BreakAsync(screen)).Placements).Status);
        await test.WithDbAsync(db => db.AdBreaks.ExecuteUpdateAsync(
            set => set.SetProperty(b => b.SettledAt, (DateTimeOffset?)null), Token));
        await test.SettleAsync();
        Assert.Equal(AdPlacementStatus.Aired, Assert.Single((await test.BreakAsync(screen)).Placements).Status);
    }

    [Fact]
    public async Task A_deleted_or_changed_screen_is_updated_in_the_plan()
    {
        await using var test = await Test.StartAsync();
        var screen = await test.ScreenAsync(new(16, 0));
        await test.CampaignAsync(airings: 1);
        await test.PlaceAndSendAsync();
        var item = Assert.Single(await test.ItemsAsync());

        await test.ChangeAsync<AdBreakTemplate>(screen, t => t.Time = new(17, 0));
        await test.PlaceAndSendAsync();
        var moved = Assert.Single(await test.ItemsAsync());
        Assert.Equal((item.Id, At(15, 0)), (moved.Id, moved.DueAt));

        await test.ChangeAsync<AdBreakTemplate>(screen, t => t.DeletedAt = At(12, 0));
        await test.PlaceAndSendAsync();
        Assert.Equal(PlayoutStatus.Cancelled, Assert.Single(await test.ItemsAsync()).Status);
    }

    [Fact]
    public async Task A_new_approved_version_replaces_the_sound()
    {
        await using var test = await Test.StartAsync();
        await test.ScreenAsync(new(16, 0));
        var id = await test.CampaignAsync(airings: 1);
        await test.PlaceAndSendAsync();

        var version = Guid.Empty;
        await test.WithDbAsync(async db =>
        {
            var spot = await db.Spots.SingleAsync(s => s.CampaignId == id, Token);
            version = await test.VersionAsync(db, spot.AudioAssetId, 2);
            spot.ApprovedVersionId = version;
            return await db.SaveChangesAsync(Token);
        });
        await test.PlaceAndSendAsync();
        Assert.Equal(version, Assert.Single(await test.ItemsAsync()).Media.Single(m => m.Position == 1).AudioVersionId);
    }

    [Fact]
    public async Task An_airing_outside_the_allowed_hours_warns_the_managers_once()
    {
        await using var test = await Test.StartAsync();
        // Mercredi : l'alcool est interdit dès 7h. Le jeudi il est permis jusqu'à 17h.
        var screen = await test.ScreenAsync(new(16, 30));
        await test.CampaignAsync(airings: 1, sector: "alcohol", start: Today.AddDays(1));
        await test.PlaceAndSendAsync();
        var tomorrow = Today.AddDays(1);
        var version = Assert.Single((await test.BreakAsync(screen, tomorrow)).Placements).AudioVersionId!.Value;

        // Remis à Liquidsoap avant un direct, passé après lui : 17h05 à la station.
        test.SetNow(At(15, 10).AddDays(1));
        await test.StudioPlayAsync(screen, version, At(15, 5).AddDays(1), 30, tomorrow);
        test.SetNow(At(16, 0).AddDays(1));
        await test.SettleAsync();
        await test.SettleAsync();
        Assert.Equal(AdPlacementStatus.Aired, Assert.Single((await test.BreakAsync(screen, tomorrow)).Placements).Status);
        var notice = Assert.Single(await test.WithDbAsync(db =>
            db.Notifications.Where(n => n.Type == "ad.forbidden_airing").ToListAsync(Token)));
        Assert.Contains("11/06/2026 17:05", notice.Data, StringComparison.Ordinal);
    }

    private sealed partial class Test : IAsyncDisposable
    {
        private readonly JobTestHost _host;
        private readonly string _audio;
        private Guid _station;
        private Guid _user;
        private Guid _jingle;
        private int _count;

        private Test(JobTestHost host, SimulatorHost simulator, string audio) =>
            (_host, Simulator, _audio) = (host, simulator, audio);

        public SimulatorHost Simulator { get; }

        public Guid? JingleVersion { get; private set; }

        public static async Task<Test> StartAsync()
        {
            var simulator = new SimulatorHost();
            simulator.Start();
            var audio = Path.Combine(Path.GetTempPath(), $"azuraportail-{Guid.NewGuid():N}");
            var host = await JobTestHost.StartAsync(configure: services => services
                .AddSingleton(simulator.Plugin)
                .AddSingleton(simulator.Native)
                .PostConfigure<AudioOptions>(options => options.Path = audio));
            var test = new Test(host, simulator, audio);
            await test.WithDbAsync(async db =>
            {
                var station = new Station { Name = "Radio", TimeZone = "Europe/Paris", Language = "fr" };
                var manager = new AppUser { StationId = station.Id, Email = "manager@radio.test", Name = "manager" };
                manager.Grants.Add(new RoleGrant
                {
                    StationId = station.Id,
                    UserId = manager.Id,
                    Role = Role.StationManager,
                });
                db.AddRange(station, manager);
                (test._station, test._user) = (station.Id, manager.Id);
                await db.SaveChangesAsync(Token);
                (test._jingle, test.JingleVersion) = await test.SoundAsync(db, AudioKind.Jingle, "Jingle pub");
                return 0;
            });
            return test;
        }

        public void SetNow(DateTimeOffset now) => _host.Time.Now = Simulator.Time.Now = now;

        public async Task<Guid> ScreenAsync(TimeOnly time)
        {
            var screen = new AdBreakTemplate
            {
                StationId = _station,
                Name = $"Écran {time}",
                Days = 0b111_1111,
                Time = time,
                Mode = PlayoutMode.Soft,
                ToleranceMinutes = 15,
                MaxSeconds = 120,
                OpeningJingleId = _jingle,
                ClosingJingleId = _jingle,
            };
            await WithDbAsync(db =>
            {
                db.Add(screen);
                return db.SaveChangesAsync(Token);
            });
            return screen.Id;
        }

        /// <param name="airings">Passages prévus.</param>
        /// <param name="sector">Secteur de l'annonceur.</param>
        /// <param name="start">Jour unique de la campagne.</param>
        /// <param name="only">Tranche d'une heure ; nulle : toute la journée.</param>
        public async Task<Guid> CampaignAsync(
            int airings, string sector = "other", DateOnly? start = null, TimeOnly? only = null)
        {
            var id = Guid.Empty;
            await WithDbAsync(async db =>
            {
                var name = $"Campagne {++_count}";
                var (asset, version) = await SoundAsync(db, AudioKind.Spot, $"Spot {_count}");
                var advertiser = new Advertiser { StationId = _station, Name = name, Sector = sector };
                var campaign = new Campaign
                {
                    StationId = _station,
                    AdvertiserId = advertiser.Id,
                    Name = name,
                    StartDate = start ?? Today,
                    EndDate = start ?? Today,
                    PlannedAirings = airings,
                    Priority = 3,
                    Status = CampaignStatus.Approved,
                    CreatedById = _user,
                    SubmittedById = _user,
                };
                db.AddRange(advertiser, campaign, Window(campaign.Id, only ?? default, only?.AddHours(1) ?? default), new Spot
                {
                    StationId = _station,
                    CampaignId = campaign.Id,
                    AudioAssetId = asset,
                    Status = SpotStatus.Approved,
                    ApprovedVersionId = version,
                    SubmittedById = _user,
                });
                id = campaign.Id;
                return await db.SaveChangesAsync(Token);
            });
            return id;
        }

        /// <summary>La campagne peut désormais passer toute la journée.</summary>
        public Task WidenAsync(Guid campaign) => WithDbAsync(async db =>
        {
            await db.Set<CampaignWindow>().Where(w => w.CampaignId == campaign).ExecuteDeleteAsync(Token);
            db.Add(Window(campaign, default, default));
            return await db.SaveChangesAsync(Token);
        });

        private static CampaignWindow Window(Guid campaign, TimeOnly start, TimeOnly end) => new()
        {
            CampaignId = campaign,
            Days = 0b111_1111,
            Start = start,
            End = end,
            Weight = 1,
        };

        private async Task<(Guid Asset, Guid Version)> SoundAsync(PortalDbContext db, string kind, string title)
        {
            var asset = new AudioAsset
            {
                StationId = _station,
                OwnerId = _user,
                Kind = kind,
                Title = title,
                Status = AudioStatus.Ready,
            };
            db.Add(asset);
            await db.SaveChangesAsync(Token);
            return (asset.Id, await VersionAsync(db, asset.Id, 1));
        }

        /// <summary>Nouvelle version retenue d'un son.</summary>
        public async Task<Guid> VersionAsync(PortalDbContext db, Guid assetId, int number)
        {
            var version = new AudioVersion
            {
                Sha256 = Convert.ToHexStringLower(SHA256.HashData(new byte[100])),
                AssetId = assetId,
                Number = number,
                Origin = AudioOrigin.Upload,
                FileId = Guid.CreateVersion7(),
                OriginalName = "pub.mp3",
                SizeBytes = 100,
                Format = "mp3",
                DurationMs = 30_000,
            };
            var originals = Directory.CreateDirectory(Path.Combine(_audio, "originals"));
            await File.WriteAllBytesAsync(
                Path.Combine(originals.FullName, version.FileId.ToString("N")), new byte[100], Token);
            db.Add(version);
            await db.SaveChangesAsync(Token);
            (await db.AudioAssets.SingleAsync(a => a.Id == assetId, Token)).Retain(version);
            await db.SaveChangesAsync(Token);
            return version.Id;
        }

        public Task ChangeAsync<T>(Guid id, Action<T> change)
            where T : Entity => WithDbAsync(async db =>
            {
                change(await db.Set<T>().SingleAsync(e => e.Id == id, Token));
                return await db.SaveChangesAsync(Token);
            });

        public Task HandleAsync(string type) => _host.WithScopeAsync(async services =>
        {
            await services.GetRequiredKeyedService<IJobHandler>(type)
                .HandleAsync(new Job { Type = type, Payload = "{}" }, Token);
            return 0;
        });

        /// <summary>Placement, envoi des écrans, envoi du plan, dans l'ordre où le worker finit par les faire.</summary>
        public async Task PlaceAndSendAsync()
        {
            foreach (var type in (string[])[PlaceAds.Type, SendAdBreaks.Type, PlaceAds.Type, PlanPusher.Type])
            {
                await HandleAsync(type);
            }
        }

        public async Task SettleAsync()
        {
            foreach (var type in (string[])[PlayCollector.Type, PlanSettler.Type, SettleAds.Type])
            {
                await HandleAsync(type);
            }
        }

        /// <summary>Le simulateur rattrape le temps écoulé.</summary>
        public async Task PlayUntilAsync(DateTimeOffset until)
        {
            SetNow(until);
            await SettleAsync();
        }

        /// <summary>Un passage tel qu'il arrive au journal.</summary>
        public async Task StudioPlayAsync(
            Guid screen, Guid version, DateTimeOffset startedAt, int seconds, DateOnly? date = null)
        {
            var item = (await BreakAsync(screen, date)).PlayoutItemId;
            var position = (await ItemsAsync()).Single(i => i.Id == item).Media
                .Single(m => m.AudioVersionId == version).Position;
            await WithDbAsync(db =>
            {
                db.Plays.Add(new Play
                {
                    StationId = _station,
                    EventId = Guid.NewGuid().ToString(),
                    Origin = PlayOrigin.Studio,
                    StartedAt = startedAt,
                    EndedAt = startedAt.AddSeconds(seconds),
                    PlanItemId = item,
                    MediaPosition = position,
                });
                return db.SaveChangesAsync(Token);
            });
        }

        public Task<AdBreak> BreakAsync(Guid screen, DateOnly? date = null) => WithDbAsync(db => db.AdBreaks.AsNoTracking()
            .Include(b => b.Placements)
            .SingleAsync(b => b.TemplateId == screen && b.Date == (date ?? Today), Token));

        public Task<List<PlayoutItem>> ItemsAsync() => WithDbAsync(db => db.PlayoutItems.AsNoTracking()
            .Include(i => i.Media.OrderBy(m => m.Position)).OrderBy(i => i.CreatedAt).ToListAsync(Token));

        public Task<List<Notification>> NoticesAsync(string type) =>
            WithDbAsync(db => db.Notifications.Where(n => n.Type == type).ToListAsync(Token));

        public Task<int> CountAsync(Guid campaign) =>
            WithDbAsync(db => db.AdPlacements.CountAsync(p => p.CampaignId == campaign, Token));

        public Task<int> CapacityAsync(Guid campaign) => _host.WithScopeAsync(services => services
            .GetRequiredService<AdCapacity>()
            .CountAsync("other", Today, Today, [new(0b111_1111, default, default)], campaign, Token));

        public Task<long> RevisionAsync() =>
            WithDbAsync(db => db.PlayoutStates.Select(s => s.Revision).SingleAsync(Token));

        public Task<T> WithDbAsync<T>(Func<PortalDbContext, Task<T>> action) =>
            _host.WithScopeAsync(services => action(services.GetRequiredService<PortalDbContext>()));

        public async ValueTask DisposeAsync()
        {
            await _host.DisposeAsync();
            await Simulator.DisposeAsync();
            if (Directory.Exists(_audio))
            {
                Directory.Delete(_audio, recursive: true);
            }
        }
    }
}
