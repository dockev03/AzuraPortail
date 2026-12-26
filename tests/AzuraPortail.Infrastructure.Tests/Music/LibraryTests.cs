using AzuraCastSimulator;
using AzuraPortail.Core;
using AzuraPortail.Core.Music;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Music;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Tests.AzuraCast;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests.Music;

/// <summary>MUS-01 sur le simulateur, qui reprend les comportements constatés sur la 0.24.3.</summary>
public sealed class LibraryTests : IAsyncLifetime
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
    public async Task The_library_is_copied_without_the_portal_sounds()
    {
        _sim.AddSound("chronique");
        Tag("musique/titre-1.mp3", media => media with
        {
            Title = "Je veux",
            Artist = "Zaz",
            Isrc = "FRAAA1000001",
            CustomFields = new Dictionary<string, string?>
            {
                ["label"] = "Play On",
                ["language"] = "fra",
                ["bpm"] = "120.4",
            },
        });

        await SyncAsync();

        var tracks = await TracksAsync();
        Assert.Equal(4, tracks.Count);
        Assert.DoesNotContain(tracks, t => t.Path.StartsWith("portail/", StringComparison.Ordinal));
        var track = tracks.Single(t => t.Title == "Je veux");
        Assert.Equal(("Play On", "fr", 120), (track.Label, track.Language, track.Bpm));
        Assert.Equal("zaz je veux", track.SearchText);
    }

    [Fact]
    public async Task A_removed_title_is_retired_on_the_second_pass_and_keeps_its_row()
    {
        await SyncAsync();
        _sim.Station.Read(s => s.Library.Remove("musique/titre-1.mp3"));

        await SyncAsync();
        Assert.All(await TracksAsync(), t => Assert.Null(t.RetiredAt));

        await SyncAsync(afterSeconds: 60); // Demande rapprochée : trop tôt pour conclure.
        Assert.All(await TracksAsync(), t => Assert.Null(t.RetiredAt));

        await SyncAsync();
        var retired = Assert.Single(await TracksAsync(), t => t.RetiredAt is not null);
        Assert.Equal("musique/titre-1.mp3", retired.Path);
        await _host.WithDbAsync(async db =>
        {
            Assert.Single(await db.TrackMedia.Where(m => m.TrackId == retired.Id).ToListAsync(Token));
            Assert.Single(await db.AuditEntries.Where(e => e.Action == "track.retired").ToListAsync(Token));
        });
    }

    [Fact]
    public async Task A_moved_file_keeps_its_track_and_both_identifiers()
    {
        await SyncAsync();
        var before = (await TracksAsync()).Single(t => t.Path == "musique/titre-2.mp3");

        _sim.Station.Read(s => s.Library.Move("musique/titre-2.mp3", "musique/pop/titre-2.mp3"));
        await SyncAsync();

        var after = (await TracksAsync()).Single(t => t.Id == before.Id);
        Assert.Equal("musique/pop/titre-2.mp3", after.Path);
        Assert.NotEqual(before.MediaRef, after.MediaRef);
        await _host.WithDbAsync(async db =>
            Assert.Equal(2, await db.TrackMedia.CountAsync(m => m.TrackId == before.Id, Token)));
        Assert.Equal(4, (await TracksAsync()).Count);
    }

    [Fact]
    public async Task A_failure_or_an_empty_list_changes_nothing()
    {
        await SyncAsync();
        _sim.Failure.Status = 503;
        await SyncAsync();
        await SyncAsync();
        Assert.NotNull(await ErrorAsync());

        _sim.Failure.Status = null;
        foreach (var track in await TracksAsync())
        {
            _sim.Station.Read(s => s.Library.Remove(track.Path));
        }

        await SyncAsync();
        await SyncAsync();

        Assert.Equal(LibrarySync.EmptyLibrary, await ErrorAsync());
        Assert.All(await TracksAsync(), t => Assert.Null(t.MissingSince));
    }

    [Fact]
    public async Task Tags_are_written_to_azuracast_and_portal_fields_survive_the_next_sync()
    {
        await SyncAsync();
        var track = (await TracksAsync()).Single(t => t.Path == "musique/titre-1.mp3");
        var sheet = Sheet(track) with { Artist = "Zaz", Language = "eng", Bpm = 100, Tags = ["été"] };

        Assert.Null(await EditAsync(e => e.UpdateAsync(_stationId, track.Id, sheet, track.UpdatedAt, Token)));
        Assert.Equal("Zaz", Media("musique/titre-1.mp3").Artist);

        Tag("musique/titre-1.mp3", media => media with
        {
            CustomFields = new Dictionary<string, string?> { ["language"] = "fr", ["bpm"] = "90" },
        });
        await SyncAsync();

        var saved = (await TracksAsync()).Single(t => t.Id == track.Id);
        Assert.Equal(("Zaz", "en", 100), (saved.Artist, saved.Language, saved.Bpm));
        Assert.Equal(["été"], saved.Tags);
    }

    [Fact]
    public async Task Nothing_changes_when_azuracast_refuses_the_tags()
    {
        await SyncAsync();
        var track = (await TracksAsync())[0];
        _sim.Failure.Status = 503;

        var error = await EditAsync(e => e.UpdateAsync(
            _stationId, track.Id, Sheet(track) with { Title = "Autre", Label = "L" }, track.UpdatedAt, Token));

        Assert.NotNull(error);
        var unchanged = (await TracksAsync()).Single(t => t.Id == track.Id);
        Assert.Equal((track.Title, (string?)null), (unchanged.Title, unchanged.Label));

        // Les champs propres au portail ne dépendent pas d'AzuraCast.
        Assert.Null(await EditAsync(e => e.UpdateAsync(
            _stationId, track.Id, Sheet(track) with { Label = "L" }, track.UpdatedAt, Token)));
    }

    [Fact]
    public async Task A_stale_sheet_or_an_invalid_value_is_refused()
    {
        await SyncAsync();
        var track = (await TracksAsync())[0];

        Assert.Equal(LibraryErrors.Changed, await EditAsync(e => e.UpdateAsync(
            _stationId, track.Id, Sheet(track), track.UpdatedAt.AddSeconds(-1), Token)));
        foreach (var sheet in new[]
        {
            Sheet(track) with { Bpm = 10 },
            Sheet(track) with { Energy = 6 },
            Sheet(track) with { Isrc = "abc" },
            Sheet(track) with { Language = "klingon" },
            Sheet(track) with { Title = " " },
        })
        {
            Assert.Equal(LibraryErrors.Invalid, await EditAsync(e =>
                e.UpdateAsync(_stationId, track.Id, sheet, track.UpdatedAt, Token)));
        }
    }

    [Fact]
    public async Task Bulk_changes_apply_to_every_title_and_report_the_failures()
    {
        await SyncAsync();
        var ids = (await TracksAsync()).Select(t => t.Id).ToList();

        var done = await EditAsync(e => e.BulkAsync(
            _stationId, ids, new(Album: "Compil", Energy: 3, AddTags: ["hit"]), Token));
        Assert.Equal((4, 0), (done.Updated, done.Failures.Count));
        Assert.All(await TracksAsync(), t => Assert.Equal(("Compil", 3), (t.Album, t.Energy)));

        _sim.Failure.Status = 503;
        var failed = await EditAsync(e => e.BulkAsync(_stationId, ids, new(Genre: "Pop"), Token));
        Assert.Equal((0, 4), (failed.Updated, failed.Failures.Count));

        var cleared = await EditAsync(e => e.BulkAsync(
            _stationId, ids, new(Energy: 0, RemoveTags: ["HIT"]), Token));
        Assert.Equal(4, cleared.Updated);
        Assert.All(await TracksAsync(), t => Assert.Equal((null, 0), (t.Energy, t.Tags.Count)));

        var tooMany = await EditAsync(e => e.BulkAsync(
            _stationId,
            [.. Enumerable.Range(0, LibraryEditor.MaxBulkFiles + 1).Select(_ => Guid.CreateVersion7())],
            new(Genre: "x"),
            Token));
        Assert.Equal(LibraryErrors.TooMany, tooMany.Error);
    }

    private static TrackSheet Sheet(Track t) => new(
        t.Title, t.Artist, t.Album, t.Genre, t.Isrc, t.Label, t.Composer, t.Language, t.Bpm, t.Energy,
        t.CategoryId, t.Tags);

    private SimMedia Media(string path) => _sim.Station.Read(s => s.Library.All.Single(m => m.Path == path));

    private void Tag(string path, Func<SimMedia, SimMedia> change) =>
        _sim.Station.Read(s => s.Library.Change(m => m.Path == path, change));

    private AuditLog Audit(PortalDbContext db) => new(db, new AuditActor(), _host.Time);

    private async Task SyncAsync(int afterSeconds = 900)
    {
        _host.Time.Now = _host.Time.Now.AddSeconds(afterSeconds);
        await _host.WithDbAsync(db => new LibrarySync(
                db, _sim.Native, Audit(db), _host.Time, NullLogger<LibrarySync>.Instance)
            .HandleAsync(new Job { Type = LibrarySync.Type, Payload = "{}" }, Token));
    }

    private async Task<T> EditAsync<T>(Func<LibraryEditor, Task<T>> action)
    {
        T result = default!;
        await _host.WithDbAsync(async db =>
            result = await action(new LibraryEditor(db, _sim.Native, Audit(db))));
        return result;
    }

    private async Task<List<Track>> TracksAsync()
    {
        List<Track> tracks = [];
        await _host.WithDbAsync(async db =>
            tracks = await db.Tracks.AsNoTracking().OrderBy(t => t.Path).ToListAsync(Token));
        return tracks;
    }

    private async Task<string?> ErrorAsync()
    {
        string? error = null;
        await _host.WithDbAsync(async db =>
            error = (await db.LibraryStates.AsNoTracking().SingleAsync(Token)).Error);
        return error;
    }
}
