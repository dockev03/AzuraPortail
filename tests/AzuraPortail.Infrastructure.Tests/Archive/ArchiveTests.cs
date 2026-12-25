using AzuraPortail.Core;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Accounts;
using AzuraPortail.Core.Archive;
using AzuraPortail.Infrastructure.Archive;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests.Archive;

/// <summary>Le flux est joué à la main, avec son avance à la connexion, sans réseau ni attente.</summary>
public sealed class ArchiveTests
{
    private const double FrameSeconds = 1152 / 44100d;

    private static readonly DateTimeOffset _noon = new(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void The_head_start_sent_by_icecast_does_not_shift_the_archive()
    {
        using var test = new Bench();
        test.Writer.Resume(_noon.AddHours(-1), _noon);

        test.Play(0, 60, burst: 4);

        var file = Assert.Single(test.Files());
        Near(_noon.AddSeconds(-4), file.Start);
        Near(_noon.AddSeconds(60), file.Start + file.Duration);
    }

    [Fact]
    public void A_cut_is_measured_to_the_second_and_repeats_nothing()
    {
        using var test = new Bench();
        test.Writer.Resume(null, _noon);
        test.Play(0, 100);
        test.Writer.Lose(_noon.AddSeconds(100), ArchiveGapCause.Stream);

        // Reprise 12 s plus tard avec 4 s d'avance : 8 s manquent vraiment.
        test.Play(112, 200, burst: 4);

        var gap = Assert.Single(test.Gaps());
        Assert.Equal(ArchiveGapCause.Stream, gap.Cause);
        Near(_noon.AddSeconds(100), gap.Start);
        Near(_noon.AddSeconds(108), gap.End!.Value);
        Assert.Equal(2, test.Files().Count);
    }

    [Fact]
    public void A_quick_reconnection_leaves_no_gap_and_no_double()
    {
        using var test = new Bench();
        test.Writer.Resume(null, _noon);
        test.Play(0, 100);
        test.Writer.Lose(_noon.AddSeconds(100), ArchiveGapCause.Stream);

        test.Play(102, 200, burst: 4);

        Assert.Empty(test.Gaps());
        var files = test.Files();
        Near(files[0].Start + files[0].Duration, files[1].Start);
    }

    [Fact]
    public void A_file_is_closed_every_hour_without_losing_a_frame()
    {
        using var test = new Bench();
        test.Writer.Resume(null, _noon.AddMinutes(-1));

        test.Play(-60, 3660);

        var files = test.Files();
        Assert.Equal(2, files.Count);
        Near(_noon.AddHours(1), files[1].Start);
        Assert.Empty(test.Gaps());
        Assert.NotNull(files[0].Sha256);
        Assert.Null(files[1].Sha256);
        Assert.Equal(test.Sent * FrameSeconds, files.Sum(f => f.Duration.TotalSeconds), 0.1);
    }

    [Fact]
    public void The_fallback_sound_is_kept_and_marked()
    {
        using var test = new Bench();
        test.Writer.Resume(null, _noon);
        test.Play(0, 30);
        test.Writer.SetFallback(true, _noon.AddSeconds(30));
        test.Play(30, 45);
        test.Writer.SetFallback(false, _noon.AddSeconds(45));

        var gap = Assert.Single(test.Gaps());
        Assert.Equal(
            new(gap.Id, _noon.AddSeconds(30), _noon.AddSeconds(45), ArchiveGapCause.Fallback), gap);
        Near(_noon.AddSeconds(45), test.Files()[0].Start + test.Files()[0].Duration);
    }

    [Fact]
    public void A_fallback_heard_on_connection_covers_its_head_start()
    {
        using var test = new Bench();
        test.Writer.Resume(_noon.AddHours(-1), _noon);
        test.Play(0, 1, burst: 4);
        test.Writer.SetFallback(true, _noon.AddSeconds(1));
        test.Play(1, 3);
        test.Writer.SetFallback(false, _noon.AddSeconds(3)); // Fini avant même que le fichier soit daté.
        test.Play(3, 20);

        var gap = Assert.Single(test.Gaps(), g => g.Cause == ArchiveGapCause.Fallback);
        Near(_noon.AddSeconds(-4), gap.Start);
        Near(_noon.AddSeconds(3), gap.End!.Value);
    }

    [Fact]
    public void A_full_disk_stops_the_archive_until_room_is_made()
    {
        using var test = new Bench();
        test.Writer.Resume(null, _noon);
        test.Play(0, 40);

        test.Storage.Free = 10;
        test.Play(40, 100);
        Assert.Equal(ArchiveGapCause.Disk, Assert.Single(test.Gaps(100)).Cause);

        test.Storage.Free = long.MaxValue;
        test.Play(100, 120);
        Assert.NotNull(Assert.Single(test.Gaps(120)).End);
    }

    [Fact]
    public async Task The_extract_holds_the_asked_frames()
    {
        using var test = new Bench();
        test.Writer.Resume(null, _noon);
        test.Play(0, 100);
        test.Writer.Lose(_noon.AddSeconds(100), ArchiveGapCause.Stopped);
        var file = test.Files()[0];
        var path = test.Storage.PathOf(file.Start);

        var (duration, sha256) = await ArchiveFile.MeasureAsync(path, Token);
        Assert.Equal(file.Duration, duration);
        Assert.Equal(file.Sha256, sha256);

        var (from, to) = await ArchiveFile.LocateAsync(
            path, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20), Token);
        Assert.Equal(0, from % 417);
        Assert.Equal(10, (to - from) / 417 * FrameSeconds, 0.06);
    }

    [Fact]
    public async Task The_database_is_rebuilt_from_the_files()
    {
        using var bench = new Bench();
        await using var host = await StartAsync(bench);

        // Base en panne pendant deux fichiers et un trou, puis arrêt brutal.
        bench.Writer.Resume(null, _noon);
        bench.Play(0, 60);
        bench.Writer.Lose(_noon.AddSeconds(60), ArchiveGapCause.Stream);
        bench.Play(90, 150);
        await host.WithDbAsync(async db =>
        {
            db.ArchiveGaps.Add(new()
            {
                StationId = await db.Stations.Select(s => s.Id).SingleAsync(Token),
                StartedAt = _noon.AddSeconds(150),
                Cause = ArchiveGapCause.Stream,
            });
            await db.SaveChangesAsync(Token);
        });

        for (var i = 0; i < 2; i++)
        {
            await host.WithScopeAsync(services => services.GetRequiredService<ArchiveCatalog>()
                .ReconcileAsync(bench.Storage.Starts(), Token));
        }

        await host.WithDbAsync(async db =>
        {
            var hours = await db.ArchiveHours.OrderBy(h => h.StartedAt).ToListAsync(Token);
            Assert.Equal(2, hours.Count);
            Assert.All(hours, h => Assert.NotNull(h.Sha256));
            // Un arrêt brutal coûte une seconde au plus : le fichier est écrit au moins à ce rythme.
            Assert.InRange(hours[1].EndedAt, _noon.AddSeconds(148.8), _noon.AddSeconds(150));

            // Le trou resté ouvert est repris par l'enregistreur, qui connaît la fin du dernier fichier.
            var gap = await db.ArchiveGaps.SingleAsync(Token);
            Near(_noon.AddSeconds(60), gap.StartedAt);
            Near(_noon.AddSeconds(90), gap.EndedAt!.Value);
        });
    }

    [Fact]
    public async Task A_long_gap_warns_once()
    {
        using var bench = new Bench();
        await using var host = await StartAsync(bench);
        bench.Writer.Resume(null, _noon);
        bench.Play(0, 60);
        bench.Writer.Lose(_noon.AddSeconds(60), ArchiveGapCause.Stream);

        foreach (var minutes in new[] { 3, 7, 8 })
        {
            host.Time.Now = _noon.AddMinutes(minutes);
            var changes = bench.Writer.Changes(host.Time.Now);
            Assert.True(await host.WithScopeAsync(services =>
                services.GetRequiredService<ArchiveCatalog>().SaveAsync(changes, Token)));
            await host.WithDbAsync(async db =>
                Assert.Equal(minutes < 5 ? 0 : 1, await db.Notifications.CountAsync(Token)));
        }

        // Reprise : la même ligne est fermée.
        bench.Play(600, 660);
        await host.WithScopeAsync(services => services.GetRequiredService<ArchiveCatalog>()
            .SaveAsync(bench.Writer.Changes(_noon.AddSeconds(660)), Token));
        await host.WithDbAsync(async db => Near(
            _noon.AddSeconds(600), (await db.ArchiveGaps.SingleAsync(Token)).EndedAt!.Value));
    }

    [Fact]
    public async Task The_purge_follows_the_retention_of_the_station()
    {
        using var bench = new Bench();
        await using var host = await StartAsync(bench);
        bench.Writer.Resume(null, _noon);
        bench.Play(0, 60);
        bench.Writer.Lose(_noon.AddSeconds(60), ArchiveGapCause.Stream);
        bench.Play(90, 150);
        bench.Writer.Lose(_noon.AddSeconds(150), ArchiveGapCause.Stopped);
        await host.WithScopeAsync(services => services.GetRequiredService<ArchiveCatalog>()
            .SaveAsync(bench.Writer.Changes(_noon.AddSeconds(150)), Token));

        foreach (var (days, left) in new[] { (89, 2), (91, 0) })
        {
            host.Time.Now = _noon.AddDays(days);
            await host.WithScopeAsync(async services =>
            {
                await services.GetRequiredKeyedService<IJobHandler>(PurgeArchive.Type)
                    .HandleAsync(new() { Type = PurgeArchive.Type, Payload = "{}" }, Token);
                return true;
            });
            Assert.Equal(left, bench.Storage.Starts().Count);
            await host.WithDbAsync(async db => Assert.Equal(left, await db.ArchiveHours.CountAsync(Token)));
        }
    }

    [Fact]
    public void Only_one_recorder_writes_at_a_time()
    {
        using var test = new Bench();
        using (var held = test.Storage.TryLock())
        {
            Assert.NotNull(held);
            Assert.Null(test.Storage.TryLock());
        }

        using var next = test.Storage.TryLock();
        Assert.NotNull(next);
    }

    private static async Task<JobTestHost> StartAsync(Bench bench)
    {
        var host = await JobTestHost.StartAsync(configure: services =>
            services.AddSingleton<ArchiveStorage>(bench.Storage));
        await host.WithDbAsync(async db =>
        {
            var station = new Station { Name = "Test", TimeZone = "Europe/Paris", Language = "fr" };
            var user = new AppUser { StationId = station.Id, Email = "a@example.test", Name = "A", IsActive = true };
            user.Grants.Add(new RoleGrant { StationId = station.Id, UserId = user.Id, Role = Role.Admin });
            db.AddRange(station, user);
            await db.SaveChangesAsync(Token);
        });
        return host;
    }

    private static void Near(DateTimeOffset expected, DateTimeOffset actual) =>
        Assert.True((expected - actual).Duration() < TimeSpan.FromSeconds(0.2), $"{expected:O} attendu, {actual:O} lu");

    private sealed class Bench : IDisposable
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(), $"archive-{Guid.NewGuid():N}");

        public Bench()
        {
            var options = Options.Create(new ArchiveOptions { Path = _path });
            Storage = new(options);
            Writer = new(Storage, options);
        }

        public TestStorage Storage { get; }

        public ArchiveWriter Writer { get; }

        public int Sent { get; private set; }

        /// <summary>Diffuse de <paramref name="from"/> à <paramref name="to"/>, en secondes depuis midi.</summary>
        public void Play(double from, double to, double burst = 0)
        {
            var frame = new byte[417];
            (frame[0], frame[1], frame[2]) = (0xFF, 0xFB, 0x90);
            var header = Mp3Header.Read(frame)!.Value;
            for (var end = from - burst + FrameSeconds; end <= to; end += FrameSeconds)
            {
                Writer.Add(frame, header, _noon.AddSeconds(Math.Max(end, from)));
                Sent++;
            }
        }

        public IReadOnlyList<ArchiveFileState> Files() => Writer.Changes(_noon.AddDays(1)).Files;

        /// <summary>Sans les trous que la reprise a effacés.</summary>
        public IReadOnlyList<ArchiveGapState> Gaps(double at = 86400) =>
            [.. Writer.Changes(_noon.AddSeconds(at)).Gaps.Where(g => g.End != g.Start)];

        public void Dispose()
        {
            Writer.Dispose();
            Directory.Delete(_path, recursive: true);
        }
    }

    private sealed class TestStorage(IOptions<ArchiveOptions> options) : ArchiveStorage(options)
    {
        public long Free { get; set; } = long.MaxValue;

        public override DiskSpace Space() => new(long.MaxValue, Free);
    }
}
