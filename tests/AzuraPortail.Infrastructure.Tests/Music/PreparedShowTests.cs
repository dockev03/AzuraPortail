using AzuraCastSimulator;
using AzuraPortail.Core;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Accounts;
using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Music;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Music;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using AzuraPortail.Infrastructure.Segments;
using AzuraPortail.Infrastructure.Tests.AzuraCast;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests.Music;

/// <summary>VT-06 et VT-07 : préparation d'une émission voice-trackée.</summary>
public sealed partial class PreparedShowTests : IAsyncLifetime
{
    /// <summary>Mercredi 10 juin 2026, 14 h à Paris.</summary>
    private static readonly DateTimeOffset _now = new(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);

    private readonly SimulatorHost _sim = new();
    private JobTestHost _host = null!;
    private Guid _stationId;
    private Guid _userId;
    private Guid _gold;
    private Guid _showId;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private SegmentActor Admin => Actor(Role.Admin, null);

    public async ValueTask InitializeAsync()
    {
        _sim.Start();
        _host = await JobTestHost.StartAsync(configure: services => services
            .AddSingleton(_sim.Plugin).AddSingleton(_sim.Native));
        await _host.WithDbAsync(async db =>
        {
            var station = new Station { Name = "Radio", TimeZone = "Europe/Paris", Language = "fr" };
            var user = new AppUser { StationId = station.Id, Email = "a@example.test", Name = "A" };
            var gold = new MusicCategory { StationId = station.Id, Name = "Gold" };
            var show = new Show { StationId = station.Id, Name = "Matinale" };
            db.AddRange(station, user, gold, show);
            await db.SaveChangesAsync(Token);
            (_stationId, _userId, _gold, _showId) = (station.Id, user.Id, gold.Id, show.Id);
        });
    }

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        await _sim.DisposeAsync();
    }

    [Fact]
    public async Task The_list_covers_the_whole_block_and_stays_frozen_off_the_air()
    {
        await TracksAsync(60);
        var block = await BlockAsync(16, 120);
        var id = await CreateAsync(block);

        var view = await ViewAsync(id);
        Assert.Equal(2, view.Items.Count(i => i.Reserve));
        Assert.InRange(view.Items.Where(i => !i.Reserve).Sum(i => i.DurationMs), 120 * 60_000 - 240_000, 124 * 60_000);
        Assert.All(view.Items, i => Assert.Empty(i.Warnings));
        Assert.Equal(view.Items.Select(i => i.TrackId).Distinct().Count(), view.Items.Count);

        // Figée : une génération des heures ne la change pas, et rien n'est envoyé à l'antenne pour elle.
        await _host.WithDbAsync(async db => Assert.False(await db.PlayoutItems.AnyAsync(Token)));
        await RunAsync(ClockPlanner.Type);
        Assert.Equal(view.Items.Select(i => i.TrackId), (await ViewAsync(id)).Items.Select(i => i.TrackId));

        Assert.Equal(PreparedErrors.Exists, (await TryCreateAsync(block)).Error);
        var slot = Assert.Single(await ServiceAsync(s => s.SlotsAsync(Admin, Token)), s => s.Id == id);
        Assert.False(slot.SlotChanged);
    }

    [Fact]
    public async Task Preparation_is_limited_to_seven_days()
    {
        await TracksAsync(30);
        var block = await BlockAsync(16, 60);
        var slots = await ServiceAsync(s => s.SlotsAsync(Admin, Token));
        Assert.Equal(2, slots.Count); // Aujourd'hui et dans 7 jours, pas au-delà.
        Assert.Equal(PreparedErrors.NotFound,
            (await ServiceAsync(s => s.CreateAsync(Admin, Today.AddDays(14), block, Token))).Error);
    }

    [Theory]
    [InlineData("2026-03-28T12:00:00Z", 29, 2)] // Passage à l'heure d'été : de 1 h à 4 h, deux heures réelles.
    [InlineData("2026-10-24T12:00:00Z", 25, 4)] // Retour à l'heure d'hiver : quatre heures réelles.
    public async Task A_clock_change_night_is_filled_for_its_real_length(string now, int day, int hours)
    {
        _host.Time.Now = _sim.Time.Now = DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture);
        await TracksAsync(80);
        var key = Guid.CreateVersion7();
        var clock = await ClockAsync();
        var month = _host.Time.Now.Month;
        await PublishAsync(clock, new SlotContent(key, DayOfWeek.Sunday, new(1, 0), 180, ScheduleKind.Music));
        key = await _host.WithScopeAsync(s => s.GetRequiredService<PortalDbContext>().Set<TemplateSlot>()
            .Select(t => t.Key).SingleAsync(Token));

        var id = (await ServiceAsync(s => s.CreateAsync(Admin, new(2026, month, day), key, Token))).Value;
        var view = await ViewAsync(id);
        Assert.InRange(view.Items.Where(i => !i.Reserve).Sum(i => i.DurationMs), hours * 3_600_000 - 240_000,
            hours * 3_600_000 + 240_000);
    }

    [Fact]
    public async Task Titles_are_edited_and_a_broken_rule_is_flagged_without_correction()
    {
        await TracksAsync(60);
        var id = await CreateAsync(await BlockAsync(16, 60));
        var view = await ViewAsync(id);
        var (first, second) = (view.Items[0], view.Items[1]);

        Assert.Null(await ServiceAsync(s => s.MoveTitleAsync(Admin, id, 0, first.Id, 1, false, Token)));
        Assert.Equal(PreparedErrors.Changed,
            await ServiceAsync(s => s.MoveTitleAsync(Admin, id, 0, first.Id, 1, false, Token)));
        view = await ViewAsync(id);
        Assert.Equal((second.TrackId, first.TrackId), (view.Items[0].TrackId, view.Items[1].TrackId));

        // Le même titre imposé plus loin : gardé, et signalé.
        var target = view.Items[5];
        Assert.Null(await ServiceAsync(s => s.ReplaceTitleAsync(
            Admin, id, view.Revision, target.Id, view.Items[0].TrackId!.Value, false, Token)));
        view = await ViewAsync(id);
        Assert.Equal([Relaxation.Title], view.Items[5].Warnings);
        Assert.True(view.Items[5].Manual);

        var count = view.Items.Count;
        Assert.Null(await ServiceAsync(s => s.AddTitleAsync(
            Admin, id, view.Revision, null, first.TrackId!.Value, false, Token)));
        view = await ViewAsync(id);
        Assert.Equal((count + 1, first.TrackId), (view.Items.Count, view.Items[0].TrackId));
        Assert.Null(await ServiceAsync(s => s.RemoveAsync(
            Admin, id, view.Revision, view.Items[0].Id, false, false, Token)));

        // Un titre retiré d'AzuraCast reste dans la liste, signalé.
        view = await ViewAsync(id);
        await _host.WithDbAsync(db => db.Tracks.Where(t => t.Id == view.Items[2].TrackId)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.RetiredAt, _now), Token));
        Assert.Contains(PreparedWarning.Unavailable, (await ViewAsync(id)).Items[2].Warnings);
        Assert.Equal(ClockErrors.TrackUnavailable, await ServiceAsync(s => s.AddTitleAsync(
            Admin, id, view.Revision, null, view.Items[2].TrackId!.Value, false, Token)));
    }

    [Fact]
    public async Task A_voice_stays_between_titles_and_a_neighbour_change_asks_first()
    {
        await TracksAsync(60);
        await _host.WithDbAsync(db => db.Tracks.ExecuteUpdateAsync(
            set => set.SetProperty(t => t.IntroEndMs, 8_000).SetProperty(t => t.OutroStartMs, 230_000), Token));
        var id = await CreateAsync(await BlockAsync(16, 60));
        var view = await ViewAsync(id);
        var sound = await SoundAsync(30_000);
        var mix = new VoiceMix(10_000, 8_000, -6);

        Assert.Equal(PreparedErrors.VoiceOrphan, await ServiceAsync(s => s.AddVoiceAsync(
            Admin, id, view.Revision, view.Items[^1].Id, sound, null, Token)));
        Assert.Equal(VoiceTrackService.MixInvalid, await ServiceAsync(s => s.AddVoiceAsync(
            Admin, id, view.Revision, view.Items[0].Id, sound, new(999_000, 0, -6), Token)));
        Assert.Null(await ServiceAsync(s => s.AddVoiceAsync(
            Admin, id, view.Revision, view.Items[0].Id, sound, mix, Token)));

        view = await ViewAsync(id);
        var voice = view.Items[1];
        Assert.Equal(("voice", mix), (voice.Kind, voice.Mix));
        Assert.Empty(voice.Warnings);

        // Déplacer un voisin : à confirmer, puis le calage repart des repères et la voix est à réécouter.
        Assert.Equal(PreparedErrors.VoiceAffected, await ServiceAsync(s => s.MoveTitleAsync(
            Admin, id, view.Revision, view.Items[2].Id, 1, false, Token)));
        Assert.Equal(view.Items.Select(i => i.TrackId), (await ViewAsync(id)).Items.Select(i => i.TrackId));
        Assert.Null(await ServiceAsync(s => s.MoveTitleAsync(
            Admin, id, view.Revision, view.Items[2].Id, 1, true, Token)));
        view = await ViewAsync(id);
        Assert.Equal((voice.Id, new VoiceMix(10_000, 8_000, -6)), (view.Items[1].Id, view.Items[1].Mix));
        Assert.Contains("needs_listening", view.Items[1].Warnings);

        Assert.Null(await ServiceAsync(s => s.SetVoiceAsync(Admin, id, view.Revision, voice.Id, mix, Token)));
        view = await ViewAsync(id);
        Assert.Empty(view.Items[1].Warnings);

        // Retirer le premier titre laisserait la voix en tête de liste.
        Assert.Equal(PreparedErrors.VoiceOrphan, await ServiceAsync(s => s.RemoveAsync(
            Admin, id, view.Revision, view.Items[0].Id, false, true, Token)));
        Assert.Null(await ServiceAsync(s => s.RemoveAsync(Admin, id, view.Revision, voice.Id, true, false, Token)));
    }

    [Fact]
    public async Task Breaks_are_shown_at_their_time()
    {
        await TracksAsync(60);
        var block = await BlockAsync(16, 60);
        var due = new DateTimeOffset(2026, 6, 10, 14, 20, 0, TimeSpan.Zero);
        await _host.WithDbAsync(async db =>
        {
            var jingle = new AudioAsset { StationId = _stationId, OwnerId = _userId, Kind = AudioKind.Jingle, Title = "J" };
            var template = new AdBreakTemplate
            {
                StationId = _stationId,
                Name = "Écran",
                Days = 127,
                Time = new(16, 20),
                Mode = PlayoutMode.Soft,
                MaxSeconds = 600,
                ToleranceMinutes = 10,
                OpeningJingleId = jingle.Id,
                ClosingJingleId = jingle.Id,
            };
            db.AddRange(jingle, template);
            db.AdBreaks.Add(new()
            {
                StationId = _stationId,
                TemplateId = template.Id,
                Date = Today,
                Name = "Écran",
                DueAt = due,
                WindowEnd = due.AddMinutes(10),
                Mode = PlayoutMode.Soft,
                MaxSeconds = 600,
                OpeningJingleId = jingle.Id,
                ClosingJingleId = jingle.Id,
            });
            await db.SaveChangesAsync(Token);
        });

        var view = await ViewAsync(await CreateAsync(block));
        var shown = Assert.Single(view.Events);
        Assert.Equal(("ad", "Écran", 600_000), (shown.Kind, shown.Label, shown.DurationMs));
        Assert.InRange(view.Items.Where(i => !i.Reserve).Sum(i => i.DurationMs), 46 * 60_000, 54 * 60_000);
    }

    [Fact]
    public async Task Rights_follow_the_show_of_the_block()
    {
        await TracksAsync(60);
        var free = await BlockAsync(16, 60);
        Assert.Equal(PreparedErrors.NotFound,
            (await ServiceAsync(s => s.CreateAsync(Actor(Role.Host, _showId), Today, free, Token))).Error);
        Assert.Empty(await ServiceAsync(s => s.SlotsAsync(Actor(Role.Host, _showId), Token)));

        var id = (await ServiceAsync(s => s.CreateAsync(Actor(Role.MusicProgrammer, null), Today, free, Token))).Value;
        Assert.Null(await ServiceAsync(s => s.GetAsync(Actor(Role.Host, _showId), id, Token)));
        Assert.Equal(PreparedErrors.NotFound, await ServiceAsync(s => s.DeleteAsync(Actor(Role.Sales, null), id, Token)));
        Assert.NotNull(await ServiceAsync(s => s.GetAsync(Actor(Role.StationManager, null), id, Token)));
        Assert.True(PreparedShowService.CanPrepare(Actor(Role.Host, _showId), _showId));
        Assert.False(PreparedShowService.CanPrepare(Actor(Role.Contributor, _showId), _showId));
        Assert.False(PreparedShowService.CanPrepare(Actor(Role.MusicProgrammer, null), _showId));
        Assert.Null(await ServiceAsync(s => s.DeleteAsync(Admin, id, Token)));
    }

    private DateOnly Today => DateOnly.FromDateTime(_host.Time.Now.UtcDateTime);

    private SegmentActor Actor(Role role, Guid? show) =>
        new(_userId, new EffectiveRights([new Grant(role, show)], otpActive: true));

    private async Task<Guid> BlockAsync(int hour, int minutes)
    {
        await PublishAsync(await ClockAsync(), new SlotContent(Guid.CreateVersion7(), DayOfWeek.Wednesday, new(hour, 0), minutes, ScheduleKind.Music));
        return await _host.WithScopeAsync(s => s.GetRequiredService<PortalDbContext>().Set<TemplateSlot>()
            .Select(t => t.Key).SingleAsync(Token));
    }

    private Task<SegmentResult<Guid>> TryCreateAsync(Guid block) =>
        ServiceAsync(s => s.CreateAsync(Admin, Today, block, Token));

    private async Task<Guid> CreateAsync(Guid block)
    {
        var result = await TryCreateAsync(block);
        Assert.Null(result.Error);
        return result.Value;
    }

    private async Task<PreparedView> ViewAsync(Guid id) =>
        Assert.IsType<PreparedView>(await ServiceAsync(s => s.GetAsync(Admin, id, Token)));

    private Task<T> ServiceAsync<T>(Func<PreparedShowService, Task<T>> action) =>
        _host.WithScopeAsync(s => action(s.GetRequiredService<PreparedShowService>()));

    private async Task<Guid> SoundAsync(int durationMs)
    {
        var id = Guid.Empty;
        await _host.WithDbAsync(async db =>
        {
            var asset = new AudioAsset
            {
                StationId = _stationId,
                OwnerId = _userId,
                ShowId = _showId,
                Kind = AudioKind.Segment,
                Title = "Voix",
                Status = AudioStatus.Ready,
            };
            db.AudioAssets.Add(asset);
            await db.SaveChangesAsync(Token);
            var version = new AudioVersion
            {
                AssetId = asset.Id,
                Number = 1,
                Origin = AudioOrigin.Upload,
                FileId = Guid.CreateVersion7(),
                OriginalName = "voix.mp3",
                SizeBytes = 100,
                Format = "mp3",
                DurationMs = durationMs,
            };
            db.AudioVersions.Add(version);
            await db.SaveChangesAsync(Token);
            asset.Retain(version);
            await db.SaveChangesAsync(Token);
            id = asset.Id;
        });
        return id;
    }

    private Task<Guid> ClockAsync() => _host.WithScopeAsync(async s =>
    {
        var (error, id) = await s.GetRequiredService<ClockEditor>().CreateAsync(_stationId, "Journée", [_gold], Token);
        Assert.Null(error);
        return id;
    });

    /// <summary>Titres de quatre minutes, chacun de son artiste.</summary>
    private Task TracksAsync(int count, double seconds = 240, Func<int, string>? language = null) =>
        _host.WithDbAsync(async db =>
        {
            for (var i = 0; i < count; i++)
            {
                var media = _sim.Station.Read(s => s.Library.Add($"musique/clock-{i}.mp3", seconds));
                var track = new Track
                {
                    StationId = _stationId,
                    AzuraCastId = media.Id,
                    MediaRef = media.UniqueId,
                    Path = media.Path,
                    Title = $"Titre {i}",
                    Artist = $"Artiste {i}",
                    LengthMs = (int)(seconds * 1000),
                    CategoryId = _gold,
                    Language = language?.Invoke(i),
                };
                db.Tracks.Add(track);
                db.TrackMedia.Add(new() { StationId = _stationId, TrackId = track.Id, MediaRef = media.UniqueId });
            }

            await db.SaveChangesAsync(Token);
        });

    private Task RunAsync(string type) => _host.WithScopeAsync(async services =>
    {
        await services.GetRequiredKeyedService<IJobHandler>(type)
            .HandleAsync(new Job { Type = type, Payload = "{}" }, Token);
        return true;
    });

    /// <summary>Le créneau, répété chaque jour de la semaine s'il dure la journée.</summary>
    private Task PublishAsync(Guid? clock, params SlotContent[] slots) => _host.WithDbAsync(async db =>
    {
        var number = await db.ScheduleVersions.CountAsync(Token) + 1;
        var version = new ScheduleVersion
        {
            StationId = _stationId,
            AuthorId = _userId,
            Status = ScheduleStatus.Published,
            Number = number,
            PublishedAt = _now,
        };
        version.Slots.AddRange(slots.SelectMany(slot => slot.DurationMinutes == 1440 && slot.Day == DayOfWeek.Wednesday
            ? Enum.GetValues<DayOfWeek>().Select(day => (Slot: slot, Day: day))
            : [(slot, slot.Day)]).Select(e => new TemplateSlot
            {
                StationId = _stationId,
                VersionId = version.Id,
                Key = Guid.CreateVersion7(),
                Day = e.Day,
                Time = e.Slot.Time,
                DurationMinutes = e.Slot.DurationMinutes,
                Kind = e.Slot.Kind,
                ShowId = e.Slot.Kind == ScheduleKind.Music ? null : _showId,
                ClockId = clock,
            }));
        db.ScheduleVersions.Add(version);
        await db.SaveChangesAsync(Token);
    });
}
