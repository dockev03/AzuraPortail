using AzuraCastSimulator;
using AzuraPortail.Core;
using AzuraPortail.Core.Music;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Music;
using AzuraPortail.Infrastructure.OnAir;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Tests.AzuraCast;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests.Music;

/// <summary>MUS-06 sur le simulateur, qui reprend les comportements mesurés sur la 0.24.3.</summary>
public sealed class CueTests : IAsyncLifetime
{
    private const string Path = "musique/titre-1.mp3";

    private readonly SimulatorHost _sim = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("azuraportail-").FullName;
    private JobTestHost _host = null!;
    private Guid _stationId;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await JobTestHost.StartAsync(configure: services => services
            .AddSingleton(_sim.Plugin).AddSingleton(_sim.Native)
            .PostConfigure<AudioOptions>(options => options.Path = _folder));
        await _host.WithDbAsync(async db =>
        {
            var station = new Station { Name = "Radio", TimeZone = "Europe/Paris", Language = "fr" };
            db.Stations.Add(station);
            await db.SaveChangesAsync(Token);
            _stationId = station.Id;
        });

        // Court : le son est vraiment décodé.
        _sim.Station.Read(s => s.Library.Add(Path, 10));
    }

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        await _sim.DisposeAsync();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public async Task Points_already_in_azuracast_are_copied_and_the_portal_ones_survive()
    {
        SetCues(new() { CueIn = 1.25, CrossStartNext = 8 });
        var id = await SyncAsync();
        Assert.Equal(new CuePoints(CueInMs: 1250, StartNextMs: 8000), (await TrackAsync()).Cues);

        var next = new CuePoints(CueInMs: 1250, IntroEndMs: 3000, OutroStartMs: 7000);
        Assert.Null(await SaveAsync(id, next, (await TrackAsync()).Cues));
        await SyncAsync();

        Assert.Equal(next, (await TrackAsync()).Cues);
        Assert.Equal(new AzuraCastCues { CueIn = 1.25 }, Cues());
    }

    [Fact]
    public async Task Only_the_changed_points_are_sent_and_the_change_is_journaled()
    {
        SetCues(new() { Amplify = -3, FadeIn = 1 });
        var id = await SyncAsync();

        Assert.Null(await SaveAsync(id, new(CueInMs: 500, FadeInMs: 1000, FadeOutMs: 0), new(FadeInMs: 1000)));

        Assert.Equal(new AzuraCastCues { Amplify = -3, CueIn = 0.5, FadeIn = 1, FadeOut = 0 }, Cues());
        await _host.WithDbAsync(async db =>
        {
            var entry = await db.AuditEntries.SingleAsync(e => e.Action == "track.cues_changed", Token);
            Assert.Contains("500", entry.After, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task A_change_made_in_azuracast_is_never_overwritten()
    {
        var id = await SyncAsync();
        SetCues(new() { CueIn = 2 });

        var error = await SaveAsync(id, new(CueInMs: 500), new());

        Assert.Equal(LibraryErrors.Changed, error);
        Assert.Equal(new AzuraCastCues { CueIn = 2 }, Cues());

        // La fiche relit AzuraCast, sans attendre la synchronisation.
        var sheet = (await SheetAsync(id))!;
        Assert.Equal((new CuePoints(CueInMs: 2000), null), (sheet.Points, sheet.Error));
        Assert.Null(await SaveAsync(id, new(CueInMs: 500), sheet.Points));
    }

    [Fact]
    public async Task A_replaced_file_is_not_written_and_loses_the_portal_points()
    {
        var id = await SyncAsync();
        Assert.Null(await SaveAsync(id, new(IntroEndMs: 3000), new()));
        _sim.Station.Read(s => s.Library.Add(Path, 20));

        Assert.Equal(LibraryErrors.Changed, await SaveAsync(id, new(CueInMs: 500), new(IntroEndMs: 3000)));

        await SyncAsync();
        Assert.Equal(new CuePoints(), (await TrackAsync()).Cues);
    }

    [Fact]
    public async Task Invalid_points_and_failures_change_nothing()
    {
        var id = await SyncAsync();
        Assert.Equal(LibraryErrors.InvalidCues, await SaveAsync(id, new(CueOutMs: 0), new()));
        Assert.Equal(LibraryErrors.NotFound, await SaveAsync(Guid.CreateVersion7(), new(), new()));

        _sim.Failure.Status = 503;
        Assert.NotNull(await SaveAsync(id, new(CueInMs: 500), new()));
        var sheet = (await SheetAsync(id))!;
        Assert.NotNull(sheet.Error);
        Assert.Null(sheet.AutoCue);
        _sim.Failure.Status = null;

        Assert.Equal(new AzuraCastCues(), Cues());
        Assert.Equal(new CuePoints(), (await TrackAsync()).Cues);
    }

    [Fact]
    public async Task Under_autocue_the_portal_replaces_the_gain_that_the_points_switch_off()
    {
        _sim.Station.Write(s => s.AutoCue = true);
        var id = await SyncAsync();
        Assert.Equal(LibraryErrors.SoundPending, await SaveAsync(id, new(CueInMs: 500), new()));
        Assert.Equal(new AzuraCastCues(), Cues());

        // La demande de mesure a survécu au refus.
        await RunSoundAsync();
        var sheet = (await SheetAsync(id))!;
        Assert.Equal((true, LibrarySoundStatus.Ready), (sheet.AutoCue, sheet.Sound));
        Assert.InRange(sheet.GainDb!.Value, -14, 14);

        Assert.Null(await SaveAsync(id, new(CueInMs: 500), new()));
        Assert.Equal(new AzuraCastCues { CueIn = 0.5, Amplify = sheet.GainDb }, Cues());

        // Sans repère, AutoCue reprend la main : le gain du portail s'en va.
        Assert.Null(await SaveAsync(id, new(), new(CueInMs: 500)));
        Assert.Equal(new AzuraCastCues(), Cues());

        // Un gain saisi à la main reste.
        SetCues(new() { Amplify = -6 });
        Assert.Null(await SaveAsync(id, new(CueInMs: 500), new()));
        Assert.Null(await SaveAsync(id, new(), new(CueInMs: 500)));
        Assert.Equal(new AzuraCastCues { Amplify = -6 }, Cues());
    }

    [Fact]
    public async Task The_sound_is_prepared_once_then_the_copy_is_deleted_and_purged()
    {
        var id = await SyncAsync();
        Assert.Equal(LibrarySoundStatus.Preparing, (await SheetAsync(id))!.Sound);
        Assert.Equal(LibrarySoundStatus.Preparing, (await SheetAsync(id))!.Sound);
        Assert.Single(await _host.JobsAsync(), j => j.Type == PrepareLibrarySound.Type);
        await RunSoundAsync();

        var track = await TrackAsync();
        await _host.WithScopeAsync(services =>
        {
            var sounds = services.GetRequiredService<LibrarySounds>();
            var storage = services.GetRequiredService<AudioStorage>();
            Assert.InRange(new FileInfo(sounds.PeaksPath(track)).Length, 495, 505); // 50 crêtes par seconde.
            Assert.True(File.Exists(sounds.PreviewPath(track)));
            Assert.False(File.Exists(storage.LibraryPath(track.Id, track.LengthMs, ".source")));

            storage.PurgeLibrary(DateTimeOffset.UtcNow.AddMinutes(-5));
            Assert.True(File.Exists(sounds.PreviewPath(track)));
            storage.PurgeLibrary(DateTimeOffset.UtcNow.AddMinutes(5));
            Assert.False(File.Exists(sounds.PreviewPath(track)));
            return Task.FromResult(true);
        });
    }

    [Fact]
    public async Task A_download_over_the_limit_is_refused()
    {
        var id = _sim.Station.Read(s => s.Library.All.Single(m => m.Path == Path).Id);
        using var copy = new MemoryStream();

        Assert.False(await _sim.Native.DownloadAsync(id, copy, 1000, Token));
        Assert.True(await _sim.Native.DownloadAsync(id, copy, 1_000_000, Token));
        Assert.Equal(44 + (10 * 16_000), copy.Length);
    }

    private AzuraCastCues Cues() => _sim.Station.Read(s => s.Library.All.Single(m => m.Path == Path).Cues);

    private void SetCues(AzuraCastCues cues) =>
        _sim.Station.Read(s => s.Library.Change(m => m.Path == Path, m => m with { Cues = cues }));

    private Task<string?> SaveAsync(Guid id, CuePoints next, CuePoints seen) => _host.WithScopeAsync(services =>
        services.GetRequiredService<CueEditor>().SaveAsync(_stationId, id, next, seen, Token));

    private Task<CueSheet?> SheetAsync(Guid id)
    {
        _host.Time.Now += TimeSpan.FromMinutes(1); // Au-delà de la mémoire de l'état du plugin.
        return _host.WithScopeAsync(s => s.GetRequiredService<CueEditor>().ReadAsync(id, Token));
    }

    private async Task RunSoundAsync()
    {
        var job = (await _host.JobsAsync()).Single(j => j.Type == PrepareLibrarySound.Type);
        await RunAsync(job);
        await _host.WithDbAsync(db => db.Jobs.Where(j => j.Id == job.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(j => j.Status, JobStatus.Done), Token));
    }

    private Task RunAsync(Job job) => _host.WithScopeAsync(async services =>
    {
        await services.GetRequiredKeyedService<IJobHandler>(job.Type).HandleAsync(job, Token);
        return true;
    });

    private async Task<Guid> SyncAsync()
    {
        _host.Time.Now += TimeSpan.FromMinutes(15);
        await RunAsync(new Job { Type = LibrarySync.Type, Payload = "{}" });
        return (await TrackAsync()).Id;
    }

    private Task<Track> TrackAsync() => _host.WithScopeAsync(s =>
        s.GetRequiredService<PortalDbContext>().Tracks.AsNoTracking().SingleAsync(t => t.Path == Path, Token));
}
