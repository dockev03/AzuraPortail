using System.Security.Cryptography;
using AzuraPortail.Core;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Accounts;
using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Music;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using AzuraPortail.Infrastructure.Plays;
using AzuraPortail.Infrastructure.Segments;
using AzuraPortail.Infrastructure.Statistics;
using AzuraPortail.Infrastructure.Tests.AzuraCast;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests.Playout;

/// <summary>
/// Enchaînement choisi (VT-03) contre le simulateur. Départ à 12:00:00 UTC, 14:00 à Paris, premier titre de 215 s.
/// Titres de 100 s, voix de 30 s, prévus à 14:02 : ils partent à 12:03:35 UTC.
/// </summary>
public sealed class VoiceTrackChainTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static DateTimeOffset At(int hour, int minute, int second = 0) =>
        new(2026, 6, 10, hour, minute, second, TimeSpan.Zero);

    [Fact]
    public async Task Three_sounds_play_in_order_and_both_titles_count_as_music()
    {
        await using var test = await Test.StartAsync();
        await test.ScheduleAsync();
        await test.AdvanceAsync(700);

        var item = await test.ItemAsync();
        Assert.Equal(PlayoutStatus.Aired, item.Status);
        Assert.Equal((At(12, 2), At(12, 7)), (item.DueAt, item.WindowEnd));
        var plays = await test.WithDbAsync(db => db.Plays.AsNoTracking().OrderBy(p => p.StartedAt).ToListAsync(Token));
        var start = plays.FindIndex(p => p.PlanItemId == item.Id);
        Assert.Equal([test.PreviousRef, test.VoiceRef, test.NextRef], plays.Skip(start).Take(3).Select(p => p.MediaRef));
        Assert.Equal([0, 1, 2], plays.Skip(start).Take(3).Select(p => p.MediaPosition));

        // Le relevé des titres (PIL-03) compte les deux titres, pas la voix.
        var log = await test.AirLogAsync();
        Assert.Equal(["Titre 1", "Titre 2"], log.Lines.Where(l => l.TrackId is not null).Select(l => l.Title));
    }

    [Theory]
    [InlineData(true)] // Retiré après l'envoi du plan.
    [InlineData(false)] // Retiré avant.
    public async Task A_removed_title_warns_and_nothing_plays(bool sentFirst)
    {
        await using var test = await Test.StartAsync();
        await test.ScheduleAsync(time: new(14, 10), send: sentFirst);
        test.RemoveNext();
        test.MoveTo(At(12, 5));
        await test.SendAsync();

        Assert.Equal(AzuraCastErrors.UnknownMedia, (await test.ItemAsync()).Issue);
        Assert.Equal(["admin@radio.test", "host@radio.test"], await test.WithDbAsync(db => db.Notifications
            .Where(n => n.Type == "playout.unknown_media")
            .Join(db.Users, n => n.UserId, u => u.Id, (_, u) => u.Email).Order().ToListAsync(Token)));

        await test.AdvanceAsync(2400);
        Assert.Equal(PlayoutStatus.Missed, (await test.ItemAsync()).Status);
        Assert.False(await test.WithDbAsync(db => db.Plays.AnyAsync(p => p.PlanItemId != null, Token)));
    }

    [Fact]
    public async Task A_title_removed_after_the_last_plan_never_leaves_the_voice_alone()
    {
        await using var test = await Test.StartAsync();
        await test.ScheduleAsync();
        test.RemoveNext();
        await test.AdvanceAsync(2400);

        Assert.Equal(PlayoutStatus.Missed, (await test.ItemAsync()).Status);
        Assert.False(await test.WithDbAsync(db => db.Plays.AnyAsync(p => p.PlanItemId != null, Token)));
    }

    [Fact]
    public async Task Nothing_leaves_during_a_live_nor_afterwards()
    {
        await using var test = await Test.StartAsync();
        await test.ScheduleAsync();
        test.MoveTo(At(12, 1));
        test.Live(true);
        test.MoveTo(At(12, 4));
        test.Live(false); // La fenêtre court encore trois minutes.
        await test.AdvanceAsync(2400);

        Assert.Equal(PlayoutStatus.Missed, (await test.ItemAsync()).Status);
        Assert.False(await test.WithDbAsync(db => db.Plays.AnyAsync(p => p.PlanItemId != null, Token)));
    }

    [Fact]
    public async Task A_live_during_the_chain_drops_what_is_left()
    {
        await using var test = await Test.StartAsync();
        await test.ScheduleAsync();
        test.MoveTo(At(12, 4)); // Premier titre à l'antenne depuis 25 s.
        test.Live(true);
        test.MoveTo(At(12, 5));
        test.Live(false);
        await test.AdvanceAsync(2400);

        var item = await test.ItemAsync();
        Assert.Equal(PlayoutStatus.Partial, item.Status);
        Assert.Equal([PlayoutStatus.Partial, PlayoutStatus.Missed, PlayoutStatus.Missed], item.Media.Select(m => m.Status));
    }

    [Fact]
    public async Task An_older_plugin_never_receives_a_chain_and_the_rest_of_the_plan_is_sent()
    {
        await using var test = await Test.StartAsync(["plan", "plays", "voice_track"]);
        await test.ScheduleAsync();
        var alone = await test.ScheduleAsync(time: new(15, 0), chain: false);

        var items = await test.WithDbAsync(db => db.PlayoutItems.AsNoTracking().ToListAsync(Token));
        Assert.Equal("voice_track_unavailable", items.Single(i => i.VoiceTrackId != alone).Issue);
        Assert.Equal((PlayoutStatus.Synced, (string?)null),
            items.Where(i => i.VoiceTrackId == alone).Select(i => (i.Status, i.Issue)).Single());
    }

    [Theory]
    [InlineData(1, false)] // Avant l'heure prévue.
    [InlineData(5, true)]
    [InlineData(10, true)] // Départ au plus tard à 12:07, fin 230 s après.
    [InlineData(11, false)]
    public async Task An_ad_break_during_the_chain_is_reported(int minute, bool expected)
    {
        await using var test = await Test.StartAsync();
        await test.WithDbAsync(db =>
        {
            var template = new AdBreakTemplate
            {
                StationId = test.StationId,
                Name = "Écran",
                Days = 0b111_1111,
                Time = new(14, 0),
                Mode = PlayoutMode.Soft,
                ToleranceMinutes = 15,
                MaxSeconds = 60,
                OpeningJingleId = test.Sound,
                ClosingJingleId = test.Sound,
            };
            db.AddRange(template, new AdBreak
            {
                StationId = test.StationId,
                TemplateId = template.Id,
                Date = new(2026, 6, 10),
                Name = "Écran",
                DueAt = At(12, minute),
                WindowEnd = At(12, minute).AddMinutes(15),
                Mode = PlayoutMode.Soft,
                MaxSeconds = 60,
                OpeningJingleId = test.Sound,
                ClosingJingleId = test.Sound,
            });
            return db.SaveChangesAsync(Token);
        });

        var check = await test.WithServiceAsync(s => s.CheckAsync(test.Host, test.Request(new(14, 2)), Token));

        Assert.Equal((null, expected), (check.Error, check.Value!.DelaysAds));
    }

    [Fact]
    public async Task A_mix_is_kept_sent_and_proven_from_the_shortened_lines()
    {
        await using var test = await Test.StartAsync();
        var mix = new VoiceMix(12_000, 8_000, -9);
        var id = await test.ScheduleAsync(mix: mix);

        Assert.Equal(mix, await test.WithDbAsync(async db => (await db.VoiceTracks.AsNoTracking()
            .SingleAsync(v => v.Id == id, Token)).Mix));
        var item = await test.ItemAsync();
        Assert.Equal([test.PreviousRef, test.VoiceRef, test.NextRef], item.Media.Select(m => m.MediaRef));
        Assert.Equal([100_000, 30_000, 100_000], item.Media.Select(m => m.DurationMs));

        await test.AdvanceAsync(700);

        // Comme AzuraCast : chaque ligne s'arrête au départ de la suivante.
        var lines = await test.WithDbAsync(db => db.Plays.AsNoTracking()
            .Where(p => p.PlanItemId == item.Id).OrderBy(p => p.MediaPosition).ToListAsync(Token));
        Assert.Equal([88, 22, 100], lines.Select(p => (p.EndedAt - p.StartedAt).TotalSeconds));
        var aired = await test.ItemAsync();
        Assert.Equal(PlayoutStatus.Aired, aired.Status);
        Assert.Equal([88_000, 30_000, 100_000], aired.Media.Select(m => m.PlayedMs!.Value));
    }

    [Fact]
    public async Task An_impossible_mix_or_one_without_songs_is_refused()
    {
        await using var test = await Test.StartAsync();
        var late = test.Request(new(14, 2));

        Assert.Equal(VoiceTrackService.MixInvalid, await ErrorAsync(late with { Mix = new(20_000, 10_001, -12) }));
        Assert.Equal(VoiceTrackService.Invalid,
            await ErrorAsync(test.Request(new(14, 2), chain: false) with { Mix = new(0, 0, 0) }));
        Assert.Equal((string?)null, await ErrorAsync(late with { Mix = new(20_000, 10_000, -12) }));

        async Task<string?> ErrorAsync(VoiceTrackRequest request) =>
            (await test.WithServiceAsync(s => s.CheckAsync(test.Host, request, Token))).Error;
    }

    [Theory]
    [InlineData("UPDATE voice_track SET voice_lead_ms = 1000")] // Calage incomplet.
    [InlineData("UPDATE voice_track SET voice_lead_ms = 0, next_lead_ms = 0, music_duck_db = -30")]
    [InlineData("UPDATE voice_track SET voice_lead_ms = 0, next_lead_ms = 0, music_duck_db = 0, "
        + "previous_track_id = NULL, next_track_id = NULL")]
    public async Task The_database_refuses_an_incoherent_mix(string sql)
    {
        await using var test = await Test.StartAsync();
        await test.ScheduleAsync();

        var error = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => test.WithDbAsync(
            db => db.Database.ExecuteSqlRawAsync(sql, Token)));

        Assert.Equal("ck_voice_track_mix", error.ConstraintName);
    }

    private sealed class Test : IAsyncDisposable
    {
        private readonly JobTestHost _host;
        private readonly SimulatorHost _simulator;
        private Guid _previous;
        private Guid _next;

        private Test(JobTestHost host, SimulatorHost simulator) => (_host, _simulator) = (host, simulator);

        public Guid StationId { get; private set; }

        public Guid Sound { get; private set; }

        public SegmentActor Host { get; private set; } = null!;

        public string PreviousRef { get; private set; } = "";

        public string VoiceRef { get; private set; } = "";

        public string NextRef { get; private set; } = "";

        public static async Task<Test> StartAsync(string[]? capabilities = null)
        {
            var simulator = new SimulatorHost();
            simulator.Start();
            var host = await JobTestHost.StartAsync(configure: services => services
                .AddSingleton(capabilities is null ? simulator.Plugin : new OlderPlugin(simulator.Plugin, capabilities))
                .AddSingleton(simulator.Native));
            var test = new Test(host, simulator);
            var station = new Station { Name = "Radio", TimeZone = "Europe/Paris", Language = "fr" };
            var show = new Show { StationId = station.Id, Name = "Nuit", Kind = ShowKind.Program };
            test.StationId = station.Id;
            test.PreviousRef = simulator.AddSound("a", 100);
            test.VoiceRef = simulator.AddSound("v");
            test.NextRef = simulator.AddSound("b", 100);
            await test.WithDbAsync(async db =>
            {
                db.Stations.Add(station);
                db.Shows.Add(show);
                User("admin", Role.Admin, null);
                User("programmer", Role.MusicProgrammer, null);
                var owner = User("host", Role.Host, show.Id);
                test.Host = new(owner, new EffectiveRights([new Grant(Role.Host, show.Id)], otpActive: true));
                test._previous = Song(1, test.PreviousRef);
                test._next = Song(2, test.NextRef);
                var asset = new AudioAsset
                {
                    StationId = station.Id,
                    OwnerId = owner,
                    ShowId = show.Id,
                    Kind = AudioKind.Segment,
                    Title = "Voix",
                    Status = AudioStatus.Ready,
                };
                db.AudioAssets.Add(asset);
                await db.SaveChangesAsync(Token);
                var version = new AudioVersion
                {
                    Sha256 = Convert.ToHexStringLower(SHA256.HashData(new byte[100])),
                    AssetId = asset.Id,
                    Number = 1,
                    Origin = AudioOrigin.Upload,
                    FileId = Guid.CreateVersion7(),
                    OriginalName = "voix.mp3",
                    SizeBytes = 100,
                    Format = "mp3",
                    DurationMs = 30_000,
                    AzuracastMediaId = test.VoiceRef,
                };
                db.AudioVersions.Add(version);
                await db.SaveChangesAsync(Token);
                asset.Retain(version);
                test.Sound = asset.Id;
                return await db.SaveChangesAsync(Token);

                Guid User(string name, Role role, Guid? showId)
                {
                    var user = new AppUser { StationId = station.Id, Email = $"{name}@radio.test", Name = name };
                    user.Grants.Add(new RoleGrant { StationId = station.Id, UserId = user.Id, Role = role, ShowId = showId });
                    db.Users.Add(user);
                    return user.Id;
                }

                Guid Song(int number, string media)
                {
                    var track = new Track
                    {
                        StationId = station.Id,
                        AzuraCastId = number,
                        MediaRef = media,
                        Path = $"{number}.mp3",
                        Title = $"Titre {number}",
                        Artist = "Groupe",
                        LengthMs = 100_000,
                    };
                    db.Tracks.Add(track);
                    db.TrackMedia.Add(new() { StationId = station.Id, TrackId = track.Id, MediaRef = media });
                    return track.Id;
                }
            });
            return test;
        }

        public VoiceTrackRequest Request(TimeOnly time, bool chain = true) => new(
            Sound, new(2026, 6, 10), time, new(2026, 6, 10), [], chain ? _previous : null, chain ? _next : null);

        /// <summary>Programme, prépare le plan et l'envoie. Prévu à 14:02, heure de Paris.</summary>
        public async Task<Guid> ScheduleAsync(TimeOnly? time = null, bool send = true, bool chain = true, VoiceMix? mix = null)
        {
            var request = Request(time ?? new(14, 2), chain) with { Mix = mix };
            var result = await WithServiceAsync(s => s.CreateAsync(Host, request, Token));
            Assert.Null(result.Error);
            if (send)
            {
                await SendAsync();
            }

            return result.Value!.Id;
        }

        public async Task SendAsync()
        {
            await HandleAsync(SendVoiceTracks.Type);
            await HandleAsync(PlanPusher.Type);
        }

        public void RemoveNext() => _simulator.Station.Write(s => s.Library.Remove("portail/b.mp3"));

        public void Live(bool live) => _simulator.Station.Write(s => s.SetLive(live, "animateur"));

        public void MoveTo(DateTimeOffset now) => _host.Time.Now = _simulator.Time.Now = now;

        public async Task AdvanceAsync(int seconds)
        {
            for (var end = _host.Time.Now.AddSeconds(seconds); _host.Time.Now < end;)
            {
                MoveTo(_host.Time.Now.AddSeconds(50));
                await HandleAsync(PlayCollector.Type);
                await HandleAsync(PlanSettler.Type);
            }
        }

        public Task<PlayoutItem> ItemAsync() => WithDbAsync(db => db.PlayoutItems.AsNoTracking()
            .Include(i => i.Media.OrderBy(m => m.Position)).SingleAsync(Token));

        public Task<T> WithDbAsync<T>(Func<PortalDbContext, Task<T>> action) => _host.WithScopeAsync(
            services => action(services.GetRequiredService<PortalDbContext>()));

        public Task<T> WithServiceAsync<T>(Func<VoiceTrackService, Task<T>> action) => _host.WithScopeAsync(
            services => action(services.GetRequiredService<VoiceTrackService>()));

        public Task<AirLogData> AirLogAsync() => _host.WithScopeAsync(services =>
            services.GetRequiredService<AirLogReport>().BuildAsync(
                StationId, StationClock.TryCreate("Europe/Paris", _host.Time)!,
                new(2026, 6, 10), new(2026, 6, 10), includeDressing: false, Token));

        public async ValueTask DisposeAsync()
        {
            await _host.DisposeAsync();
            await _simulator.DisposeAsync();
        }

        private Task HandleAsync(string type) => _host.WithScopeAsync(async services =>
        {
            await services.GetRequiredKeyedService<IJobHandler>(type)
                .HandleAsync(new Job { Type = type, Payload = "{}" }, Token);
            return 0;
        });
    }

    /// <summary>Plugin d'une version précédente : mêmes routes, capacités réduites.</summary>
    private sealed class OlderPlugin(IAzuraCastPluginClient plugin, string[] capabilities) : IAzuraCastPluginClient
    {
        public async Task<PluginHealth> GetHealthAsync(CancellationToken cancellationToken) =>
            await plugin.GetHealthAsync(cancellationToken) with { Capabilities = capabilities };

        public Task PutPlanAsync(BroadcastPlan plan, CancellationToken cancellationToken)
        {
            Assert.All(plan.Items, item => Assert.Single(item.Media)); // Il refuserait le plan entier.
            return plugin.PutPlanAsync(plan, cancellationToken);
        }

        public Task PutItemAsync(PlanItem item, CancellationToken cancellationToken) =>
            plugin.PutItemAsync(item, cancellationToken);

        public Task DeleteItemAsync(Guid id, CancellationToken cancellationToken) =>
            plugin.DeleteItemAsync(id, cancellationToken);

        public Task<PluginQueue> GetQueueAsync(CancellationToken cancellationToken) =>
            plugin.GetQueueAsync(cancellationToken);

        public Task<PlayPage> GetPlaysAsync(string? after, int limit, CancellationToken cancellationToken) =>
            plugin.GetPlaysAsync(after, limit, cancellationToken);

        public Task<PluginAudience> GetAudienceAsync(
            IReadOnlyList<AudienceWindow> windows, CancellationToken cancellationToken) =>
            plugin.GetAudienceAsync(windows, cancellationToken);
    }
}
