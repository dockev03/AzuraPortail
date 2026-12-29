using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Music;
using AzuraPortail.Core.Recordings;
using AzuraPortail.Core.Schedules;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AzuraPortail.Api.Tests;

/// <summary>
/// Portée par émission : tous les rôles possibles sur une émission n'ouvrent rien d'une autre. Les demandes sont
/// valides, pour que le refus vienne des droits et non de la saisie.
/// </summary>
public sealed class ShowScopeTests
{
    private const string Secret = "SECRET";

    private static CancellationToken Token => TestContext.Current.CancellationToken;


    /// <summary>Listes qui nomment à dessein toute émission. La grille publiée est même publique.</summary>
    private static readonly string[] _stationWide = ["/api/schedule"];

    /// <summary>Gestion de la station : un rôle limité à une émission n'y entre pas.</summary>
    private static readonly string[] _stationWideOnly =
    [
        "/api/ad-breaks", "/api/ad-rules", "/api/advertisers", "/api/airlog", "/api/api-keys", "/api/audit",
        "/api/campaigns", "/api/closures", "/api/devices", "/api/jingles", "/api/schedule", "/api/settings",
        "/api/users",
    ];

    /// <summary>Exceptions voulues à la liste ci-dessus, justifiées une par une.</summary>
    private static readonly string[] _openToShowRoles = ["GET /api/schedule : 200"];

    /// <summary>
    /// Sans émission visée : ce qui est à soi (compte, notifications, planning, réservations), la bibliothèque
    /// (écritures vérifiées ci-dessus), les routes qui ignorent les sessions, et l'archive (ArchiveTests).
    /// </summary>
    private static readonly string[] _testedElsewhere =
    [
        "/api/account", "/api/archive", "/api/billing", "/api/music", "/api/notifications", "/api/planning",
        "/api/studio-bookings", "/api/studio/v1",
    ];

    private static bool Under(ServedRoute route, string[] prefixes) =>
        prefixes.Any(prefix => route.Pattern.StartsWith(prefix, StringComparison.Ordinal));

    private static bool Matches(string pattern, string path) =>
        Regex.IsMatch(
            path.Split('?')[0].TrimEnd('/'),
            "^" + Regex.Replace(pattern.TrimEnd('/'), @"\{[^}]+\}", "[^/]+") + "$");

    [Fact]
    public async Task Every_role_on_one_show_opens_nothing_of_another()
    {
        await using var host = await PortalHost.StartAsync();
        var own = await host.AddShowAsync("Matinale");
        var other = await host.AddShowAsync($"{Secret}-emission");
        var ownerId = await host.AddUserAsync("auteur@example.test", otp: false, new Grant(Role.Contributor, other));
        await host.AddUserAsync("resp@example.test", otp: true, new Grant(Role.StationManager, null));
        await host.AddUserAsync("monteur@example.test", otp: false, new Grant(Role.Editor, other));
        await host.AddUserAsync(
            "voisin@example.test", otp: true,
            [.. Enum.GetValues<Role>().Where(AccessMatrix.CanBeLimitedToShow).Select(role => new Grant(role, own))]);
        var sound = await SoundAsync(host, other, ownerId);
        var owner = await host.SignInAsync("auteur@example.test");
        var manager = await host.SignInAsync("resp@example.test");

        var segment = await IdAsync(await owner.PostAsync("/api/segments",
            new { showId = other, soundId = sound, date = "2026-06-11", time = "07:30:00" }));
        var upload = await IdAsync(await owner.PostAsync("/api/uploads",
            new { fileName = $"{Secret}.mp3", size = 1000, fingerprint = new string('a', 64), showId = other }));
        var task = await IdAsync(await owner.PostAsync("/api/montage",
            new { soundId = sound, instructions = $"{Secret} consignes", date = "2026-06-20", time = "18:00:00" }));
        var slot = await IdAsync(await manager.PostAsync($"/api/shows/{other}/slots",
            new { days = new[] { "monday" }, time = "07:30:00" }));
        // Un son à part : celui d'une chronique en attente ne peut pas être une intervention.
        var voiceSound = await SoundAsync(host, other, ownerId);
        var voiceRequest = new { soundId = voiceSound, date = "2026-06-12", time = "09:00:00", validTo = "2026-06-12", days = Array.Empty<string>() };
        var voice = await owner.PostAsync("/api/voice-tracks", voiceRequest);
        Assert.Equal(HttpStatusCode.NoContent, voice.StatusCode);
        var voiceId = await IdFromDbAsync(host, db => db.VoiceTracks.Select(v => v.Id));
        var blockKey = await PublishAsync(host, ownerId, other);
        var sheet = $"/api/rundowns/2026-06-10/{blockKey}";
        var lineId = await IdAsync(await manager.PostAsync($"{sheet}/lines",
            new { line = new { type = "mic", label = $"{Secret} ligne", durationSeconds = 60 } }));
        var prepared = await PrepareAsync(host, ownerId, other);
        var (recording, part) = await RecordAsync(host, other);
        var attacker = await host.SignInAsync("voisin@example.test");

        var line = new { line = new { type = "mic", label = "Essai", durationSeconds = 60 } };
        var edit = new { startMs = 0, endMs = 10_000, cuts = Array.Empty<object>(), fadeInMs = 0, fadeOutMs = 0 };
        var segmentRequest = new { showId = other, soundId = sound, date = "2026-06-11", time = "08:30:00" };
        (string Method, string Path, object? Body)[] attacks =
        [
            ("GET", $"/api/shows/{other}", null),
            ("GET", $"/api/shows/{other}/image", null),
            ("PUT", $"/api/shows/{other}", new { name = "Pris", kind = "program" }),
            ("PUT", $"/api/shows/{other}/members", new { members = Array.Empty<object>() }),
            ("PUT", $"/api/shows/{other}/image", new { }),
            ("DELETE", $"/api/shows/{other}/image", null),
            ("GET", $"/api/shows/{other}/policies", null),
            ("PUT", $"/api/shows/{other}/policies", new { policies = Array.Empty<object>() }),
            ("POST", $"/api/shows/{other}/slots", new { days = new[] { "monday" }, time = "10:00:00" }),
            ("PUT", $"/api/slots/{slot}/fallback", new { soundId = sound }),
            ("DELETE", $"/api/slots/{slot}", null),
            ("GET", $"/api/sounds/{sound}/preview", null),
            ("GET", $"/api/sounds/{sound}/peaks", null),
            ("PUT", $"/api/sounds/{sound}/version", new { versionId = Guid.NewGuid() }),
            ("POST", $"/api/sounds/{sound}/edit", edit),
            ("PUT", $"/api/sounds/{sound}/expiry", new { date = "2026-07-01", time = "10:00:00" }),
            ("DELETE", $"/api/sounds/{sound}", null),
            ("POST", "/api/uploads",
                new { fileName = "x.mp3", size = 1000, fingerprint = new string('b', 64), showId = other }),
            ("GET", $"/api/uploads/{upload}", null),
            ("PUT", $"/api/uploads/{upload}?offset=0", new { }),
            ("POST", $"/api/uploads/{upload}/complete", new { }),
            ("DELETE", $"/api/uploads/{upload}", null),
            ("POST", "/api/segments", segmentRequest),
            ("POST", "/api/segments/check", segmentRequest),
            ("PUT", $"/api/segments/{segment}", segmentRequest),
            ("POST", $"/api/segments/{segment}/approve", new { versionId = Guid.NewGuid() }),
            ("POST", $"/api/segments/{segment}/reject", new { reason = "Non" }),
            ("POST", $"/api/segments/{segment}/withdraw", new { }),
            ("POST", "/api/montage",
                new { soundId = sound, instructions = "x", date = "2026-06-20", time = "18:00:00" }),
            ("GET", $"/api/montage/editors?showId={other}", null),
            ("PUT", $"/api/montage/{task}", new { instructions = "x", date = "2026-06-21", time = "18:00:00" }),
            ("POST", $"/api/montage/{task}/take", new { }),
            ("POST", $"/api/montage/{task}/release", new { }),
            ("POST", $"/api/montage/{task}/deliver", new { versionId = Guid.NewGuid() }),
            ("POST", $"/api/montage/{task}/return", new { versionId = Guid.NewGuid(), reason = "Non" }),
            ("POST", $"/api/montage/{task}/accept", new { versionId = Guid.NewGuid() }),
            ("POST", $"/api/montage/{task}/cancel", new { }),
            ("POST", $"/api/montage/{task}/comments", new { versionId = Guid.NewGuid(), text = "x" }),
            ("DELETE", $"/api/montage/{task}/comments/{Guid.NewGuid()}", null),
            ("GET", $"/api/montage/{task}/preview?version={Guid.NewGuid()}", null),
            ("GET", $"/api/montage/{task}/peaks", null),
            ("GET", $"/api/montage/{task}/source", null),
            ("POST", $"/api/montage/{task}/edit", edit),
            ("POST", "/api/voice-tracks", voiceRequest),
            ("POST", "/api/voice-tracks/check", voiceRequest),
            ("DELETE", $"/api/voice-tracks/{voiceId}", null),
            ("GET", $"/api/prepared-shows/{prepared}", null),
            ("DELETE", $"/api/prepared-shows/{prepared}", null),
            ("POST", $"/api/prepared-shows/{prepared}/titles", new { revision = 0, afterId = (Guid?)null, trackId = sound }),
            ("PUT", $"/api/prepared-shows/{prepared}/titles/{sound}", new { revision = 0, trackId = sound }),
            ("POST", $"/api/prepared-shows/{prepared}/titles/{sound}/move", new { revision = 0, step = 1 }),
            ("DELETE", $"/api/prepared-shows/{prepared}/titles/{sound}?revision=0", null),
            ("POST", $"/api/prepared-shows/{prepared}/voices", new { revision = 0, afterId = sound, soundId = sound }),
            ("PUT", $"/api/prepared-shows/{prepared}/voices/{sound}", new { revision = 0 }),
            ("DELETE", $"/api/prepared-shows/{prepared}/voices/{sound}?revision=0", null),
            ("GET", $"/api/recorded-shows/{recording}", null),
            ("POST", "/api/recorded-shows", new { date = "2026-06-17", blockKey }),
            ("PUT", $"/api/recorded-shows/{recording}", new { title = "Pris" }),
            ("DELETE", $"/api/recorded-shows/{recording}", null),
            ("POST", $"/api/recorded-shows/{recording}/parts", new { }),
            ("PUT", $"/api/recorded-shows/{recording}/parts/order", new { partIds = new[] { part } }),
            ("PUT", $"/api/recorded-shows/{recording}/parts/{part}", new { adBreakAfter = true }),
            ("DELETE", $"/api/recorded-shows/{recording}/parts/{part}", null),
            ("PUT", $"/api/recorded-shows/{recording}/parts/{part}/tracks", new { tracks = Array.Empty<object>() }),
            ("PUT", $"/api/recorded-shows/{recording}/parts/{part}/version", new { versionId = Guid.NewGuid() }),
            ("GET", $"/api/recorded-shows/{recording}/parts/{part}/preview", null),
            ("POST", "/api/uploads",
                new { fileName = "x.mp3", size = 1000, fingerprint = new string('c', 64), recordingPartId = part }),
            ("GET", sheet, null),
            ("POST", sheet, new { }),
            ("POST", $"{sheet}/lines", line),
            ("PUT", $"/api/rundowns/lines/{lineId}", new { version = 1, line = line.line }),
            ("DELETE", $"/api/rundowns/lines/{lineId}", null),
            ("POST", $"/api/rundowns/lines/{lineId}/lock", new { }),
            ("DELETE", $"/api/rundowns/lines/{lineId}/lock", null),
            ("POST", $"/api/rundowns/lines/{lineId}/move", new { }),
            ("POST", $"/api/rundowns/lines/{lineId}/restore", new { }),
            ("GET", $"/api/reports/2026-06-10/{blockKey}/pdf", null),
            ("GET", $"/api/statistics/history?showId={other}", null),
            ("GET", $"/api/statistics/history/csv?showId={other}", null),
        ];

        var opened = new List<string>();
        foreach (var (method, path, body) in attacks)
        {
            var response = await attacker.SendAsync(new HttpMethod(method), path, body);
            if (response.StatusCode is not (HttpStatusCode.Forbidden or HttpStatusCode.NotFound))
            {
                opened.Add($"{method} {path} : {(int)response.StatusCode}");
            }
        }

        Assert.True(opened.Count == 0, string.Join(Environment.NewLine, opened));

        // Aucune liste ne doit nommer l'autre émission, ses sons ou ses consignes.
        var routes = RouteCatalog.Protected(host.Services);
        var named = new List<string>();
        foreach (var route in routes.Where(r => r.Method == "GET" && !r.Pattern.Contains('{')))
        {
            var response = await attacker.GetAsync(route.Path);
            var text = await response.Content.ReadAsStringAsync(Token);
            if (text.Contains(Secret, StringComparison.Ordinal))
            {
                named.Add(route.Pattern);
            }
        }

        Assert.Equal(_stationWide, named);

        // Un droit limité à une émission ne vaut jamais pour toute la station. Un refus après lecture de la
        // saisie (400) trahirait une route ouverte.
        var passed = new List<string>();
        foreach (var route in routes.Where(r => Under(r, _stationWideOnly) || (Under(r, ["/api/music"]) && r.Method != "GET")))
        {
            var response = await attacker.SendAsync(
                new HttpMethod(route.Method), route.Path, route.Method is "POST" or "PUT" ? new { } : null);
            if (response.StatusCode is not (HttpStatusCode.Forbidden or HttpStatusCode.NotFound))
            {
                passed.Add($"{route} : {(int)response.StatusCode}");
            }
        }

        Assert.Equal(_openToShowRoles, passed);

        var unattacked = routes
            .Where(r => r.Pattern.Contains('{') && !Under(r, _stationWideOnly) && !Under(r, _testedElsewhere))
            .Where(r => !attacks.Any(a => a.Method == r.Method && Matches(r.Pattern, a.Path)))
            .Select(r => r.ToString());
        Assert.Empty(unattacked);
        await host.WithDbAsync(async db =>
        {
            Assert.Null((await db.AudioAssets.SingleAsync(a => a.Id == sound, Token)).ExpiresAt);
            Assert.Null((await db.SegmentSlots.SingleAsync(s => s.Id == slot, Token)).DeletedAt);
            Assert.Null((await db.VoiceTracks.SingleAsync(v => v.Id == voiceId, Token)).CancelledAt);
            Assert.Equal(1, await db.Segments.CountAsync(Token));
            Assert.Equal(1, await db.PreparedShows.CountAsync(Token));
            Assert.False((await db.RecordingParts.SingleAsync(Token)).AdBreakAfter);
        });
    }

    /// <summary>Une liste préparée d'un créneau musique de cette émission.</summary>
    private static async Task<Guid> PrepareAsync(PortalHost host, Guid author, Guid show)
    {
        var id = Guid.Empty;
        await host.WithDbAsync(async db =>
        {
            var station = await db.Stations.Select(s => s.Id).SingleAsync(Token);
            var clock = new MusicClock { StationId = station, Name = "Heure" };
            var list = new PreparedShow
            {
                StationId = station,
                BlockKey = Guid.NewGuid(),
                Date = new(2026, 6, 12),
                StartsAt = host.Time.Now.AddDays(2),
                EndsAt = host.Time.Now.AddDays(2).AddHours(1),
                ClockId = clock.Id,
                ShowId = show,
                PreparedById = author,
            };
            db.AddRange(clock, list);
            await db.SaveChangesAsync(Token);
            id = list.Id;
        });
        return id;
    }

    /// <summary>Une émission enregistrée de cette émission, avec une partie.</summary>
    private static async Task<(Guid Recording, Guid Part)> RecordAsync(PortalHost host, Guid show)
    {
        var ids = (Guid.Empty, Guid.Empty);
        await host.WithDbAsync(async db =>
        {
            var station = await db.Stations.Select(s => s.Id).SingleAsync(Token);
            var recording = new Recording
            {
                StationId = station,
                ShowId = show,
                Date = new(2026, 6, 17),
                BlockKey = Guid.NewGuid(),
                Title = $"{Secret} émission",
                StartsAt = host.Time.Now.AddDays(7),
                DurationMinutes = 60,
            };
            var part = new RecordingPart { StationId = station, RecordingId = recording.Id, Position = 0 };
            recording.Parts.Add(part);
            db.Recordings.Add(recording);
            await db.SaveChangesAsync(Token);
            ids = (recording.Id, part.Id);
        });
        return ids;
    }

    /// <summary>Un direct le mercredi matin pour cette émission : conducteur et rapport existent.</summary>
    private static async Task<Guid> PublishAsync(PortalHost host, Guid author, Guid show)
    {
        var key = Guid.NewGuid();
        await host.WithDbAsync(async db =>
        {
            var station = await db.Stations.Select(s => s.Id).SingleAsync(Token);
            var version = new ScheduleVersion
            {
                StationId = station,
                AuthorId = author,
                Status = ScheduleStatus.Published,
                Number = 1,
                PublishedAt = host.Time.Now,
            };
            version.Slots.Add(new TemplateSlot
            {
                StationId = station,
                Key = key,
                Day = DayOfWeek.Wednesday,
                Time = new(7, 0),
                DurationMinutes = 120,
                Kind = ScheduleKind.Live,
                ShowId = show,
            });
            db.ScheduleVersions.Add(version);
            await db.SaveChangesAsync(Token);
        });
        return key;
    }

    private static async Task<Guid> IdAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Token);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<Guid> IdFromDbAsync(
        PortalHost host, Func<Infrastructure.Persistence.PortalDbContext, IQueryable<Guid>> query)
    {
        var id = Guid.Empty;
        await host.WithDbAsync(async db => id = await query(db).SingleAsync(Token));
        return id;
    }

    private static async Task<Guid> SoundAsync(PortalHost host, Guid show, Guid owner)
    {
        var id = Guid.Empty;
        await host.WithDbAsync(async db =>
        {
            var asset = new AudioAsset
            {
                StationId = await db.Stations.Select(s => s.Id).SingleAsync(Token),
                OwnerId = owner,
                ShowId = show,
                Kind = AudioKind.Segment,
                Title = $"{Secret}-son",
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
                OriginalName = $"{Secret}.mp3",
                SizeBytes = 100,
                Format = "mp3",
                DurationMs = 30_000,
            };
            db.AudioVersions.Add(version);
            await db.SaveChangesAsync(Token);
            asset.Retain(version);
            await db.SaveChangesAsync(Token);
            id = asset.Id;
        });
        return id;
    }
}
