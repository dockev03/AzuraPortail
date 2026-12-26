using AzuraCastSimulator;
using AzuraPortail.Core;
using AzuraPortail.Core.Music;
using AzuraPortail.Core.Plays;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Music;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Tests.AzuraCast;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests.Music;

/// <summary>MUS-02 et MUS-05 sur le simulateur, qui reprend les pièges constatés sur la 0.24.3.</summary>
public sealed class PlaylistTests : IAsyncLifetime
{
    private readonly SimulatorHost _sim = new();
    private JobTestHost _host = null!;
    private Guid _stationId;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await JobTestHost.StartAsync();
        await _host.WithDbAsync(async db =>
        {
            var station = new Station { Name = "Radio", TimeZone = "Europe/Paris", Language = "fr" };
            db.Stations.Add(station);
            await db.SaveChangesAsync(Token);
            _stationId = station.Id;
        });
    }

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        await _sim.DisposeAsync();
    }

    [Fact]
    public async Task Playlists_are_copied_with_their_members_and_never_modified_without_attachment()
    {
        _sim.Station.Read(s => s.Library.SetPlaylists(MediaId(1), [1]));
        await SyncAsync();
        var playlist = Assert.Single(await PlaylistsAsync());
        Assert.Equal(("default", 3, false), (playlist.Name, playlist.Weight, playlist.Attached));
        Assert.Equal([1], (await TrackAsync(1)).PlaylistIds);

        var seen = new PlaylistSettings("default", 3, true);
        Assert.Equal(PlaylistErrors.NotAttached,
            await EditAsync(e => e.UpdateAsync(_stationId, playlist.Id, seen with { Weight = 9 }, seen, Token)));
        var category = await CategoryAsync(1, 2);
        Assert.Equal(PlaylistErrors.NotAttached,
            await EditAsync(e => e.SetFeedAsync(_stationId, playlist.Id, category, Token)));
        await FeedAsync();

        Assert.Equal(3, Remote(1).Weight);
        Assert.Equal([1], Media(1).Playlists);
        Assert.Empty(Media(2).Playlists);
    }

    [Fact]
    public async Task A_change_made_in_azuracast_is_not_overwritten()
    {
        await SyncAsync();
        var created = await EditAsync(e => e.CreateAsync(_stationId, "Gold", 5, Token));
        Assert.Null(created.Error);
        var id = _sim.Station.Read(s => s.Library.Playlists.Single(p => p.Name == "Gold").Id);
        var seen = new PlaylistSettings("Gold", 5, true);
        _sim.Station.Read(s => s.Library.ChangePlaylist(id, p => p with { Weight = 8 }));

        Assert.Equal(PlaylistErrors.Changed,
            await EditAsync(e => e.UpdateAsync(_stationId, created.Id, seen with { Weight = 2 }, seen, Token)));
        Assert.Equal(8, Remote(id).Weight);

        var current = seen with { Weight = 8 };
        Assert.Null(await EditAsync(e => e.UpdateAsync(
            _stationId, created.Id, current with { Enabled = false }, current, Token)));
        Assert.Equal((8, false), (Remote(id).Weight, Remote(id).IsEnabled));
    }

    [Theory]
    [InlineData("DEFAULT", 3, PlaylistErrors.NameTaken)]
    [InlineData("Gold", 0, PlaylistErrors.Invalid)]
    [InlineData("Gold", 26, PlaylistErrors.Invalid)]
    [InlineData(" ", 3, PlaylistErrors.Invalid)]
    public async Task The_portal_refuses_what_azuracast_would_accept(string name, int weight, string error)
    {
        var result = await EditAsync(e => e.CreateAsync(_stationId, name, weight, Token));

        Assert.Equal(error, result.Error);
        Assert.Single(_sim.Station.Read(s => s.Library.Playlists));
    }

    [Fact]
    public async Task A_fed_playlist_follows_its_category_and_keeps_the_others()
    {
        await SyncAsync();
        var (playlist, remote) = await CreateAsync("Gold");
        // Titre 1 déjà en rotation générale, titre 3 ajouté à la main dans « Gold ».
        _sim.Station.Read(s => s.Library.SetPlaylists(MediaId(1), [1]));
        _sim.Station.Read(s => s.Library.SetPlaylists(MediaId(3), [remote, 1]));
        var category = await CategoryAsync(1, 2);
        await SyncAsync();

        var (preview, error) = await EditAsync(e => e.PreviewFeedAsync(_stationId, playlist, category, Token));
        Assert.Null(error);
        Assert.Equal((2, 1), (preview!.Added, preview.Removed));

        Assert.Null(await EditAsync(e => e.SetFeedAsync(_stationId, playlist, category, Token)));
        await FeedAsync();

        Assert.Equal([1, remote], Media(1).Playlists.Order());
        Assert.Equal([remote], Media(2).Playlists);
        Assert.Equal([1], Media(3).Playlists);
        Assert.Equal([1, remote], (await TrackAsync(1)).PlaylistIds);
        Assert.Null((await PlaylistsAsync()).Single(p => p.Id == playlist).FeedError);
    }

    [Fact]
    public async Task An_empty_category_a_deleted_playlist_or_a_failure_removes_nothing()
    {
        await SyncAsync();
        var (playlist, remote) = await CreateAsync("Gold");
        _sim.Station.Read(s => s.Library.SetPlaylists(MediaId(1), [1, remote]));
        var empty = await CategoryAsync();
        Assert.Null(await EditAsync(e => e.SetFeedAsync(_stationId, playlist, empty, Token)));

        await FeedAsync();
        Assert.Equal([1, remote], Media(1).Playlists.Order());
        Assert.Equal(PlaylistErrors.CategoryEmpty, (await PlaylistsAsync()).Single(p => p.Id == playlist).FeedError);

        var category = await CategoryAsync(2);
        Assert.Null(await EditAsync(e => e.SetFeedAsync(_stationId, playlist, category, Token)));
        _sim.Failure.Status = 503;
        await FeedAsync();
        _sim.Failure.Status = null;
        Assert.Equal([1, remote], Media(1).Playlists.Order());

        // Supprimée dans AzuraCast : l'écrire retirerait le titre de partout.
        _sim.Station.Read(s => s.Library.RemovePlaylist(remote));
        await FeedAsync();
        Assert.Equal([1], Media(1).Playlists);
        Assert.Empty(Media(2).Playlists);

        await SyncAsync();
        Assert.DoesNotContain(await PlaylistsAsync(), p => p.Id == playlist);
    }

    [Fact]
    public async Task The_report_counts_the_journal_and_forecasts_the_rotation()
    {
        foreach (var number in new[] { 1, 2, 3, 4 })
        {
            _sim.Station.Read(s => s.Library.SetPlaylists(MediaId(number), [1]));
        }

        _sim.Station.Read(s => s.Library.SetTags(MediaId(3), null, "Zaz", null, null, "FRAAA1000003"));
        await SyncAsync();
        await SetLanguageAsync(1, "fr");
        await SetLanguageAsync(2, "en");
        await SetLanguageAsync(3, "fr");
        var dressing = await CategoryAsync();
        var portal = Guid.CreateVersion7().ToString();
        var at = new DateTimeOffset(2026, 6, 10, 8, 0, 0, TimeSpan.Zero); // 10 h à Paris.
        await _host.WithDbAsync(async db =>
        {
            db.QuotaSlots.Add(new QuotaSlot
            {
                StationId = _stationId,
                Name = "Matin",
                Days = QuotaSlot.AllDays,
                Start = new(6, 30),
                End = new(12, 0),
                Threshold = 40,
            });
            db.Plays.AddRange(
                Play("h24:1", at, MediaRef(1)),
                Play("h24:2", at.AddMinutes(4), MediaRef(2)),
                Play("h24:3", at.AddMinutes(8), MediaRef(4)),
                Play("h24:4", at.AddMinutes(12), portal, planItem: Guid.CreateVersion7()),
                // Studio : reconnu par ISRC, puis un titre inconnu pendant le même direct vu par AzuraCast.
                Play("s:1", at.AddMinutes(16), null, PlayOrigin.Studio, isrc: "FR-AAA-10-00003"),
                Play("s:2", at.AddMinutes(20), null, PlayOrigin.Studio, title: "Inconnu"),
                Play("h24:5", at.AddMinutes(16), null, live: true),
                // Après la tranche du matin, et la veille : hors compte pour l'un.
                Play("h24:6", at.AddHours(5), MediaRef(1)),
                Play("h24:7", at.AddDays(-1), MediaRef(1)));
            await db.SaveChangesAsync(Token);
        });

        var day = new DateOnly(2026, 6, 10);
        var report = await ReportAsync(day, day);

        var all = report.Rows[0];
        var morning = report.Rows[1];
        Assert.Equal((3, 1, 1, 0), Counts(all));
        Assert.Equal((2, 1, 1, 0), Counts(morning));
        Assert.Equal((0.5, 0.75), (morning.Share, morning.HighShare));
        Assert.Equal((1, 1), (morning.Excluded, morning.Unidentified));
        Assert.Equal((0.5, 0.75), (morning.ForecastShare, morning.ForecastHighShare));
        Assert.Equal(1, report.UnknownInRotation);
        Assert.Equal(1, Assert.Single(report.UnknownTracks).Plays);
        Assert.False(report.Incomplete);

        // Le titre sans langue devient de l'habillage : il sort du calcul.
        await _host.WithDbAsync(async db =>
        {
            (await db.MusicCategories.SingleAsync(c => c.Id == dressing, Token)).ExcludedFromQuota = true;
            (await db.Tracks.SingleAsync(t => t.MediaRef == MediaRef(4), Token)).CategoryId = dressing;
            await db.SaveChangesAsync(Token);
        });
        var after = (await ReportAsync(day, day)).Rows[1];
        Assert.Equal((2, 1, 0, 0), Counts(after));
        Assert.Equal(2, after.Excluded);
    }

    private static (int, int, int, int) Counts(QuotaRow row) =>
        (row.Aired.French, row.Aired.Other, row.Aired.Unknown, row.Aired.Instrumental);

    private Play Play(
        string id,
        DateTimeOffset at,
        string? media,
        string origin = PlayOrigin.H24,
        bool live = false,
        string? isrc = null,
        string? title = null,
        Guid? planItem = null) => new()
        {
            StationId = _stationId,
            EventId = id,
            Origin = origin,
            StartedAt = at,
            EndedAt = at.AddMinutes(3),
            MediaRef = media,
            Live = live,
            Isrc = isrc,
            Title = title,
            PlanItemId = planItem,
        };

    private async Task<QuotaData> ReportAsync(DateOnly from, DateOnly to)
    {
        QuotaData report = null!;
        await _host.WithDbAsync(async db =>
            report = await new QuotaReport(db, _host.Time).BuildAsync(_stationId, from, to, Token));
        return report;
    }

    private Task SetLanguageAsync(int number, string language) => _host.WithDbAsync(db => db.Tracks
        .Where(t => t.MediaRef == MediaRef(number))
        .ExecuteUpdateAsync(set => set.SetProperty(t => t.Language, language), Token));

    private SimMedia Media(int number) =>
        _sim.Station.Read(s => s.Library.All.Single(m => m.Path == $"musique/titre-{number}.mp3"));

    private int MediaId(int number) => Media(number).Id;

    private string MediaRef(int number) => Media(number).UniqueId;

    private SimPlaylist Remote(int id) => _sim.Station.Read(s => s.Library.Playlists.Single(p => p.Id == id));

    private async Task<Track> TrackAsync(int number)
    {
        var media = MediaRef(number);
        Track track = null!;
        await _host.WithDbAsync(async db =>
            track = await db.Tracks.AsNoTracking().SingleAsync(t => t.MediaRef == media, Token));
        return track;
    }

    private async Task<List<Playlist>> PlaylistsAsync()
    {
        List<Playlist> playlists = [];
        await _host.WithDbAsync(async db => playlists = await db.Playlists.AsNoTracking().ToListAsync(Token));
        return playlists;
    }

    private async Task<Guid> CategoryAsync(params int[] numbers)
    {
        var category = new MusicCategory { StationId = _stationId, Name = Guid.NewGuid().ToString("N") };
        var media = numbers.Select(MediaRef).ToList();
        await _host.WithDbAsync(async db =>
        {
            db.MusicCategories.Add(category);
            await db.SaveChangesAsync(Token);
            await db.Tracks.Where(t => media.Contains(t.MediaRef))
                .ExecuteUpdateAsync(set => set.SetProperty(t => t.CategoryId, category.Id), Token);
        });
        return category.Id;
    }

    private async Task<(Guid Id, int Remote)> CreateAsync(string name)
    {
        var result = await EditAsync(e => e.CreateAsync(_stationId, name, 3, Token));
        Assert.Null(result.Error);
        return (result.Id, _sim.Station.Read(s => s.Library.Playlists.Single(p => p.Name == name).Id));
    }

    private AuditLog Audit(PortalDbContext db) => new(db, new AuditActor(), _host.Time);

    private async Task SyncAsync()
    {
        _host.Time.Now = _host.Time.Now.AddSeconds(900);
        await _host.WithDbAsync(db => new LibrarySync(
                db, _sim.Native, Audit(db), _host.Time, NullLogger<LibrarySync>.Instance)
            .HandleAsync(new Job { Type = LibrarySync.Type, Payload = "{}" }, Token));
    }

    private Task FeedAsync() => _host.WithScopeAsync(async services =>
    {
        var db = services.GetRequiredService<PortalDbContext>();
        await new PlaylistFeed(
                db, _sim.Native, services.GetRequiredService<JobQueue>(), _host.Time,
                NullLogger<PlaylistFeed>.Instance)
            .HandleAsync(new Job { Type = PlaylistFeed.Type, Payload = "{}" }, Token);
        return true;
    });

    private Task<T> EditAsync<T>(Func<PlaylistEditor, Task<T>> action) => _host.WithScopeAsync(services =>
    {
        var db = services.GetRequiredService<PortalDbContext>();
        return action(new PlaylistEditor(
            db, _sim.Native, Audit(db), services.GetRequiredService<JobQueue>(), _host.Time));
    });
}
