using AzuraCastSimulator;
using AzuraPortail.Core;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Accounts;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Music;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Recordings;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Music;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using AzuraPortail.Infrastructure.Plays;
using AzuraPortail.Infrastructure.Recordings;
using AzuraPortail.Infrastructure.Statistics;
using AzuraPortail.Infrastructure.Tests.AzuraCast;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests.Recordings;

/// <summary>
/// PAD-04 et PAD-05, contre le simulateur. Mercredi 10 juin 2026, 14 h à Paris ; l'émission passe de 16 h à 17 h
/// (14 h à 15 h UTC), en trois parties de 15 minutes, avec une coupure après chacune des deux premières.
/// </summary>
public sealed class RecordingAiringTests : IAsyncLifetime
{
    private static readonly DateTimeOffset _now = new(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);

    private readonly SimulatorHost _sim = new();
    private OlderPlugin _older = null!;
    private JobTestHost _host = null!;
    private Guid _stationId;
    private Guid _userId;
    private Guid _showId;
    private Guid _key;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static DateTimeOffset At(int hour, int minute, int second = 0) =>
        new(2026, 6, 10, hour, minute, second, TimeSpan.Zero);

    public async ValueTask InitializeAsync()
    {
        _sim.Start();
        _older = new(_sim.Plugin);
        _host = await JobTestHost.StartAsync(configure: services => services
            .AddSingleton<IAzuraCastPluginClient>(_older).AddSingleton(_sim.Native));
        await _host.WithDbAsync(async db =>
        {
            var station = new Station { Name = "Radio", TimeZone = "Europe/Paris", Language = "fr" };
            var show = new Show { StationId = station.Id, Name = "Matinale" };
            var user = new AppUser
            {
                StationId = station.Id,
                Email = "anim@example.test",
                Name = "A",
                Grants = { new() { StationId = station.Id, Role = Role.Host, ShowId = show.Id } },
            };
            var other = new AppUser { StationId = station.Id, Email = "autre@example.test", Name = "X" };
            db.AddRange(station, show, user, other);
            await db.SaveChangesAsync(Token);
            (_stationId, _userId, _showId) = (station.Id, user.Id, show.Id);
        });
        await PublishAsync(ScheduleKind.Recorded);
    }

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        await _sim.DisposeAsync();
    }

    [Fact]
    public async Task Parts_and_screens_pass_in_order_and_every_part_is_proven()
    {
        var id = await RecordingAsync(15, 15, 15);
        await ScreenAsync("Premier", At(14, 12), PlayoutMode.Soft); // Dû trois minutes avant la coupure.
        await ScreenAsync("Second", At(14, 33), PlayoutMode.Strict); // Dû après, et strict : il ne coupe rien.
        await SendAsync();

        var show = await ShowAsync();
        Assert.Equal((At(14, 0), At(15, 0), 3, id), (show.DueAt, show.WindowEnd, show.Media.Count, show.RecordingId));
        Assert.Equal([0, 1], show.Airing!.Breaks.Select(b => b.After));
        Assert.Equal(PreparedState.Ready, (await ViewAsync(id)).State);

        await AdvanceToAsync(At(14, 20));
        var view = await ViewAsync(id);
        Assert.Equal(PreparedState.OnAir, view.State);
        Assert.Equal([PlayoutStatus.Aired, null, null], view.Parts.Select(p => p.AirStatus));

        await AdvanceToAsync(At(15, 30));
        Assert.Equal([(true, 0), (false, 0), (true, 1), (false, 0), (true, 2)], await OrderAsync());
        Assert.All(await ItemsAsync(), i => Assert.Equal(PlayoutStatus.Aired, i.Status));
        view = await ViewAsync(id);
        Assert.Equal(PlayoutStatus.Aired, view.State);
        Assert.All(view.Parts, p => Assert.InRange(p.PlayedMs!.Value, 898_000, 902_000));
        Assert.Empty(await NotifiedAsync());
    }

    [Fact]
    public async Task A_screen_too_far_from_any_break_is_announced_and_does_not_pass_during_the_show()
    {
        await RecordingAsync(15, 15, 15);
        await ScreenAsync("Loin", At(14, 7), PlayoutMode.Soft, tolerance: 3);
        await SendAsync();
        Assert.Empty(await NotifiedAsync());

        await AdvanceToAsync(At(13, 1));
        var warning = Assert.Single(await NotifiedAsync());
        Assert.Equal("recording.warning", warning.Type);
        Assert.Contains("Loin (16:07)", warning.Data, StringComparison.Ordinal);

        await AdvanceToAsync(At(15, 30));
        Assert.Equal([(true, 0), (true, 1), (true, 2)], await OrderAsync());
        Assert.Equal(PlayoutStatus.Missed, (await ItemsAsync()).Single(i => i.Source == PlayoutSource.AdBreak).Status);
        Assert.Single(await NotifiedAsync());
    }

    [Fact]
    public async Task The_part_on_air_ends_and_the_ones_after_the_slot_do_not_pass()
    {
        var id = await RecordingAsync(40, 30, 5);
        await SendAsync();
        Assert.Equal([false, false, true], (await ViewAsync(id)).Parts.Select(p => p.WontAir));
        Assert.Contains(RecordingProblem.PartsCut, (await ViewAsync(id)).Problems);

        await AdvanceToAsync(At(16, 0));
        var show = await ShowAsync();
        Assert.Equal(PlayoutStatus.Partial, show.Status);
        Assert.Equal([PlayoutStatus.Aired, PlayoutStatus.Aired, PlayoutStatus.Cancelled], show.Media.Select(m => m.Status));
        Assert.Equal(["recording.warning", "recording.incomplete"], (await NotifiedAsync()).Select(n => n.Type));
    }

    [Fact]
    public async Task A_missing_part_is_skipped_and_named()
    {
        var id = await RecordingAsync(15, null, 15);
        await SendAsync();
        await AdvanceToAsync(At(13, 1));

        Assert.Contains("sautées : 2.", Assert.Single(await NotifiedAsync()).Data, StringComparison.Ordinal);
        await AdvanceToAsync(At(15, 30));
        Assert.Equal([PlayoutStatus.Aired, null, PlayoutStatus.Aired], (await ViewAsync(id)).Parts.Select(p => p.AirStatus));
    }

    [Fact]
    public async Task Without_a_ready_part_nothing_is_sent_and_the_auto_dj_keeps_the_slot()
    {
        var id = await RecordingAsync(15, 15);
        await SendAsync();
        await _host.WithDbAsync(db => db.AudioAssets.ExecuteUpdateAsync(
            set => set.SetProperty(a => a.Status, AudioStatus.Rejected), Token));
        await SendAsync();

        Assert.Equal(PlayoutStatus.Cancelled, Assert.Single(await ItemsAsync()).Status);
        await AdvanceToAsync(At(13, 1));
        Assert.Equal("hold_empty", (await ViewAsync(id)).State);
        Assert.Equal("recording.held", Assert.Single(await NotifiedAsync()).Type);
        await AdvanceToAsync(At(14, 30));
        Assert.Empty(await OrderAsync());
    }

    [Fact]
    public async Task A_slot_that_leaves_the_grid_or_a_deletion_withdraws_the_show()
    {
        var id = await RecordingAsync(15);
        await SendAsync();
        await PublishAsync(ScheduleKind.Live);
        await SendAsync();
        Assert.Equal("hold_slot", (await ViewAsync(id)).State);
        Assert.Equal("recording.held", Assert.Single(await NotifiedAsync()).Type);

        await PublishAsync(ScheduleKind.Recorded);
        await SendAsync();
        Assert.Equal(PreparedState.Ready, (await ViewAsync(id)).State);
        Assert.Null(await ServiceAsync(s => s.DeleteAsync(Rights, id, Token)));
        Assert.All(await ItemsAsync(), i => Assert.Equal(PlayoutStatus.Cancelled, i.Status));
        await SendAsync();
        await AdvanceToAsync(At(14, 30));
        Assert.Empty(await OrderAsync());
    }

    [Fact]
    public async Task A_live_stops_the_show_and_warns_once()
    {
        var id = await RecordingAsync(15, 15, 15);
        await SendAsync();
        await AdvanceToAsync(At(14, 20));
        _sim.Station.Write(s => s.SetLive(true, "animateur"));
        await AdvanceToAsync(At(14, 30));
        _sim.Station.Write(s => s.SetLive(false, ""));
        await AdvanceToAsync(At(14, 40));
        Assert.Equal(PreparedState.Stopped, (await ViewAsync(id)).State);

        await AdvanceToAsync(At(16, 0));
        Assert.Equal([PlayoutStatus.Aired, PlayoutStatus.Partial, PlayoutStatus.Missed],
            (await ShowAsync()).Media.Select(m => m.Status));
        Assert.Equal("recording.stopped", Assert.Single(await NotifiedAsync()).Type);
    }

    [Fact]
    public async Task An_older_plugin_leaves_the_slot_to_the_auto_dj_and_strict_screens_keep_their_time()
    {
        var id = await RecordingAsync(15, 15, 15);
        await ScreenAsync("Strict", At(14, 20), PlayoutMode.Strict);
        _older.Capabilities = ["plan", "strict", "show"];
        await SendAsync();
        await RunAsync(SendRecordings.Type);

        Assert.Equal("hold_plugin", (await ViewAsync(id)).State);
        Assert.Equal("recording.held", Assert.Single(await NotifiedAsync()).Type);
        Assert.Equal((PlanItemKind.AdBreak, PlanItemMode.Strict), _older.Sent!.Items.Select(i => (i.Kind, i.Mode)).Single());

        _older.Capabilities = null; // Plugin mis à jour : vu au prochain envoi du plan.
        Move(_host.Time.Now.AddMinutes(10));
        await SendAsync();
        Assert.Equal(PreparedState.Ready, (await ViewAsync(id)).State);
        Assert.All(_older.Sent!.Items, i => Assert.Equal(PlanItemMode.Soft, i.Mode));
    }

    [Fact]
    public async Task The_plan_follows_the_screens_until_five_minutes_before()
    {
        await RecordingAsync(15, 15, 15);
        await SendAsync();
        var before = await ShowAsync();
        await SendAsync();
        Assert.Equal(before.Media.Select(m => m.Id), (await ShowAsync()).Media.Select(m => m.Id)); // Rien à refaire.

        await ScreenAsync("Premier", At(14, 15), PlayoutMode.Soft);
        await SendAsync();
        Assert.Single((await ShowAsync()).Airing!.Breaks);

        await AdvanceToAsync(At(13, 56));
        await ScreenAsync("Tardif", At(14, 32), PlayoutMode.Soft);
        await SendAsync();
        Assert.Single((await ShowAsync()).Airing!.Breaks);
    }

    [Theory]
    [InlineData("2026-03-28T12:00:00Z", "2026-03-29T00:30:00Z", 30)] // De 1 h 30 à 2 h 30, qui n'existe pas : fini à 3 h.
    [InlineData("2026-10-24T12:00:00Z", "2026-10-24T23:30:00Z", 60)] // 1 h 30 avant le retour à l'heure d'hiver.
    public async Task The_slot_is_sent_at_its_real_time_on_a_clock_change_night(string now, string start, int minutes)
    {
        var from = DateTimeOffset.Parse(start, System.Globalization.CultureInfo.InvariantCulture);
        Move(DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture));
        await PublishAsync(ScheduleKind.Recorded, DayOfWeek.Sunday, new(1, 30));
        await RecordingAsync(from, 15);
        await SendAsync();

        var show = await ShowAsync();
        Assert.Equal((from, from.AddMinutes(minutes)), (show.DueAt, show.WindowEnd));
    }

    [Fact]
    public async Task The_studio_reads_where_screens_go_and_what_passed()
    {
        var id = await FromStudioAsync(await RecordingAsync(15, 15, 15));
        await ScreenAsync("Début", At(14, 1), PlayoutMode.Soft, tolerance: 3);
        await ScreenAsync("Loin", At(14, 7), PlayoutMode.Soft, tolerance: 3);
        await SendAsync();

        var view = await StudioViewAsync(id);
        Assert.Equal([(-1, false), (null, true)], view.Screens.Select(s => (s.After, s.Unplaced)));
        Assert.Contains(RecordingProblem.ScreenUnplaced, view.Problems);
        Assert.Equal(PreparedState.Ready, view.State);

        await AdvanceToAsync(At(15, 30));
        view = await StudioViewAsync(id);
        Assert.Equal((RecordingStatus.Ready, PlayoutStatus.Aired), (view.Status, view.State));
        Assert.All(view.Parts, p => Assert.Equal(PlayoutStatus.Aired, p.AirStatus));
        Assert.Equal([PlayoutStatus.Aired, PlayoutStatus.Missed], view.Screens.Select(s => s.AirStatus));
    }

    [Theory]
    [InlineData(5, PlayoutStatus.Missed)]
    [InlineData(20, PlayoutStatus.Partial)]
    public async Task The_studio_reads_a_show_stopped_by_a_live(int minute, string expected)
    {
        var id = await FromStudioAsync(await RecordingAsync(15, 15));
        await SendAsync();
        await AdvanceToAsync(minute == 5 ? At(13, 58) : At(14, minute));
        _sim.Station.Write(s => s.SetLive(true, "animateur"));
        await AdvanceToAsync(At(16, 0));

        Assert.Equal(expected, (await StudioViewAsync(id)).State);
    }

    [Fact]
    public async Task A_measured_title_unknown_to_the_library_keeps_its_length_and_isrc()
    {
        await RecordingAsync(15);
        await TracksAsync(0, (60, "Inconnu", "Groupe"), (870, "Coupé par la fin", "Groupe"));
        await _host.WithDbAsync(db => db.RecordingTracks.ExecuteUpdateAsync(
            set => set.SetProperty(t => t.DurationMs, 200_000).SetProperty(t => t.Isrc, "FRZ037500120"), Token));
        await SendAsync();
        await AdvanceToAsync(At(16, 0));

        var clock = StationClock.TryCreate("Europe/Paris", _host.Time)!;
        var day = new DateOnly(2026, 6, 10);
        var (lines, _) = await _host.WithScopeAsync(s => ActivatorUtilities.CreateInstance<AirLogReport>(s)
            .BuildAsync(_stationId, clock, day, day, includeDressing: true, Token));
        var declared = lines.Where(l => l.Declared).ToList();
        Assert.Equal([200, 30], declared.Select(l => Math.Round(l.Duration!.Value.TotalSeconds)));
        Assert.All(declared, l => Assert.Equal("FRZ037500120", l.Isrc));
    }

    [Fact]
    public async Task Declared_titles_are_listed_apart_from_proven_ones()
    {
        await _host.WithDbAsync(db =>
        {
            db.Tracks.Add(new()
            {
                StationId = _stationId,
                AzuraCastId = 9999,
                MediaRef = "connu",
                Path = "a.mp3",
                Title = "Été indien",
                Artist = "Joe Dassin",
                LengthMs = 240_000,
                Language = "fr",
            });
            return db.SaveChangesAsync(Token);
        });
        await RecordingAsync(15, 15);
        await TracksAsync(0, (60, "Été indien", "Joe Dassin"), (870, "Été indien", "Joe Dassin"), (300, "Inconnu", null));
        await TracksAsync(1, (0, "Au début", "Groupe"), (600, "Jamais passé", "Groupe"));
        await SendAsync();
        await AdvanceToAsync(At(14, 20));
        _sim.Station.Write(s => s.SetLive(true, "animateur"));
        await AdvanceToAsync(At(16, 0));

        var clock = StationClock.TryCreate("Europe/Paris", _host.Time)!;
        var day = new DateOnly(2026, 6, 10);
        var (lines, _) = await _host.WithScopeAsync(s => ActivatorUtilities.CreateInstance<AirLogReport>(s)
            .BuildAsync(_stationId, clock, day, day, includeDressing: true, Token));
        var declared = lines.Where(l => l.Declared).ToList();
        Assert.Equal(["Été indien", "Inconnu", "Été indien", "Au début"], declared.Select(l => l.Title));
        // Connu : sa durée, sans dépasser la fin de la partie. Inconnu : aucune durée inventée.
        Assert.Equal([240, null, 30, null], declared.Select(l => l.Duration is { } d ? Math.Round(d.TotalSeconds) : (double?)null));
        Assert.All(lines.Where(l => l.Title.StartsWith("Matinale", StringComparison.Ordinal)), l => Assert.False(l.Declared));
        await _host.WithDbAsync(async db =>
        {
            Assert.Equal(4, await db.DeclaredTracks.CountAsync(Token));
            Assert.False(await db.Plays.AnyAsync(p => p.Title == "Inconnu", Token)); // Jamais une preuve.
        });
        await RunAsync(PlanSettler.Type);
        await _host.WithDbAsync(async db => Assert.Equal(4, await db.DeclaredTracks.CountAsync(Token)));
    }

    private EffectiveRights Rights => new([new Grant(Role.Host, _showId)], otpActive: false);

    private Task<Guid> RecordingAsync(params int?[] minutes) => RecordingAsync(At(14, 0), minutes);

    /// <param name="minutes">Durée de chaque partie, nulle : rien n'est déposé.</param>
    private async Task<Guid> RecordingAsync(DateTimeOffset start, params int?[] minutes)
    {
        var id = Guid.Empty;
        await _host.WithDbAsync(async db =>
        {
            var recording = new Recording
            {
                StationId = _stationId,
                ShowId = _showId,
                Date = DateOnly.FromDateTime(start.ToOffset(TimeSpan.FromHours(2)).DateTime),
                BlockKey = _key,
                Title = "Matinale",
                StartsAt = start,
                DurationMinutes = 60,
            };
            db.Add(recording);
            await db.SaveChangesAsync(Token);
            for (var i = 0; i < minutes.Length; i++)
            {
                var asset = minutes[i] is { } length ? await SoundAsync(db, $"partie{i}", length * 60) : (Guid?)null;
                db.Add(new RecordingPart
                {
                    StationId = _stationId,
                    RecordingId = recording.Id,
                    Position = i,
                    AudioAssetId = asset,
                    AdBreakAfter = i < minutes.Length - 1,
                });
            }

            await db.SaveChangesAsync(Token);
            id = recording.Id;
        });
        return id;
    }

    private async Task<Guid> SoundAsync(PortalDbContext db, string name, int seconds)
    {
        var asset = new AudioAsset
        {
            StationId = _stationId,
            OwnerId = _userId,
            Kind = AudioKind.Recorded,
            Title = name,
            Status = AudioStatus.Ready,
        };
        db.Add(asset);
        await db.SaveChangesAsync(Token);
        var version = new AudioVersion
        {
            AssetId = asset.Id,
            Number = 1,
            Origin = AudioOrigin.Upload,
            FileId = Guid.CreateVersion7(),
            OriginalName = "a.mp3",
            SizeBytes = 100,
            Format = "mp3",
            DurationMs = seconds * 1000,
            AzuracastMediaId = _sim.Station.Read(s => s.Library.Add($"portail/{name}.mp3", seconds)).UniqueId,
        };
        db.Add(version);
        await db.SaveChangesAsync(Token);
        asset.Retain(version);
        await db.SaveChangesAsync(Token);
        return asset.Id;
    }

    private Task TracksAsync(int position, params (int Seconds, string Title, string? Artist)[] tracks) =>
        _host.WithDbAsync(async db =>
        {
            var part = await db.RecordingParts.SingleAsync(p => p.Position == position, Token);
            db.RecordingTracks.AddRange(tracks.Select(t => new RecordingTrack
            {
                PartId = part.Id,
                OffsetMs = t.Seconds * 1000,
                Title = t.Title,
                Artist = t.Artist,
            }));
            await db.SaveChangesAsync(Token);
        });

    private Task ScreenAsync(string label, DateTimeOffset dueAt, string mode, int tolerance = 10) =>
        _host.WithScopeAsync(async s =>
        {
            var media = _sim.Station.Read(sim => sim.Library.Add($"portail/{label}.mp3", 30));
            await s.GetRequiredService<PlayoutPlan>().PublishAsync(_stationId, new(
                PlayoutSource.AdBreak, label, dueAt, dueAt.AddMinutes(tolerance), mode,
                [new(media.UniqueId, label, null, TimeSpan.FromSeconds(30))]), Token);
            return true;
        });

    private Task PublishAsync(string kind, DayOfWeek day = DayOfWeek.Wednesday, TimeOnly? time = null) =>
        _host.WithDbAsync(async db =>
        {
            _key = _key == Guid.Empty ? Guid.CreateVersion7() : _key;
            var version = new ScheduleVersion
            {
                StationId = _stationId,
                AuthorId = _userId,
                Status = ScheduleStatus.Published,
                Number = await db.ScheduleVersions.CountAsync(Token) + 1,
                PublishedAt = _host.Time.Now,
            };
            version.Slots.Add(new()
            {
                StationId = _stationId,
                VersionId = version.Id,
                Key = _key,
                Day = day,
                Time = time ?? new(16, 0),
                DurationMinutes = 60,
                Kind = kind,
                ShowId = _showId,
            });
            db.Add(version);
            await db.SaveChangesAsync(Token);
        });

    private Task RunAsync(string type) => _host.WithScopeAsync(async services =>
    {
        await services.GetRequiredKeyedService<IJobHandler>(type)
            .HandleAsync(new Job { Type = type, Payload = "{}" }, Token);
        return true;
    });

    private async Task SendAsync()
    {
        await RunAsync(SendRecordings.Type);
        await RunAsync(PlanPusher.Type);
        await RunAsync(SendRecordings.Type);
    }

    private void Move(DateTimeOffset now) => _host.Time.Now = _sim.Time.Now = now;

    private async Task AdvanceToAsync(DateTimeOffset end)
    {
        while (_host.Time.Now < end)
        {
            Move(_host.Time.Now.AddSeconds(50) < end ? _host.Time.Now.AddSeconds(50) : end);
            await RunAsync(PlayCollector.Type);
            await RunAsync(PlanSettler.Type);
            await RunAsync(PlanPusher.Type);
            await RunAsync(SendRecordings.Type);
        }
    }

    private Task<T> ServiceAsync<T>(Func<RecordingService, Task<T>> action) =>
        _host.WithScopeAsync(s => action(s.GetRequiredService<RecordingService>()));

    private async Task<RecordingDetail> ViewAsync(Guid id) => (await ServiceAsync(s => s.GetAsync(Rights, id, Token)))!;

    private async Task<List<PlayoutItem>> ItemsAsync()
    {
        List<PlayoutItem> items = [];
        await _host.WithDbAsync(async db => items = await db.PlayoutItems.AsNoTracking()
            .Include(i => i.Media.OrderBy(m => m.Position)).ToListAsync(Token));
        return items;
    }

    private async Task<Guid> FromStudioAsync(Guid id)
    {
        await _host.WithDbAsync(db => db.Recordings.Where(r => r.Id == id)
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.DeclaredHash, new string('0', 64)), Token));
        return id;
    }

    private async Task<RecordingDetail> StudioViewAsync(Guid id) => (await _host.WithScopeAsync(
        s => s.GetRequiredService<StudioRecordings>().GetAsync(new(Guid.Empty, _stationId), id, Token)))!.Value.Detail;

    private async Task<PlayoutItem> ShowAsync() => (await ItemsAsync()).Single(i => i.Source == PlayoutSource.Show);

    /// <summary>Ce qui est passé du plan, dans l'ordre : partie de l'émission ou non, et position.</summary>
    private async Task<List<(bool Show, int Position)>> OrderAsync()
    {
        List<(bool, int)> order = [];
        await _host.WithDbAsync(async db => order = [.. (await db.Plays.AsNoTracking().Where(p => p.PlanItemId != null)
            .OrderBy(p => p.StartedAt)
            .Join(db.PlayoutItems, p => p.PlanItemId, i => i.Id, (p, i) => new { p.StartedAt, i.Source, p.MediaPosition })
            .ToListAsync(Token)).OrderBy(p => p.StartedAt).Select(p => (p.Source == PlayoutSource.Show, p.MediaPosition!.Value))]);
        return order;
    }

    private async Task<List<(string Type, string Data)>> NotifiedAsync()
    {
        List<(string, string)> sent = [];
        await _host.WithDbAsync(async db => sent = [.. (await db.Notifications.AsNoTracking()
            .OrderBy(n => n.CreatedAt).ToListAsync(Token)).Select(n => (n.Type, n.Data))]);
        return sent;
    }

    /// <summary>Le plugin du simulateur, dont on peut réduire les capacités.</summary>
    private sealed class OlderPlugin(IAzuraCastPluginClient plugin) : IAzuraCastPluginClient
    {
        /// <summary>Nul : celles du simulateur.</summary>
        public string[]? Capabilities { get; set; }

        public BroadcastPlan? Sent { get; private set; }

        public async Task<PluginHealth> GetHealthAsync(CancellationToken cancellationToken)
        {
            var health = await plugin.GetHealthAsync(cancellationToken);
            return Capabilities is null ? health : health with { Capabilities = Capabilities };
        }

        public Task PutPlanAsync(BroadcastPlan plan, CancellationToken cancellationToken)
        {
            Sent = plan;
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
