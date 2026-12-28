using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Archive;
using AzuraPortail.Core.Audit;
using AzuraPortail.Infrastructure.Archive;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Api.Tests.Devices;

/// <summary>Archive lue par le studio (PIL-04). L'horloge du test est mise juste après le son écrit.</summary>
public sealed class StudioArchiveTests
{
    private const string List = "/api/studio/v1/archive";

    private const int FrameLength = 417;

    private const double FrameSeconds = 1152 / 44100d;

    private static readonly DateTimeOffset _two = new(2026, 6, 10, 14, 0, 0, TimeSpan.Zero);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Only_a_paired_antenna_live_enters()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await AdminAsync(host);
        var (studio, id) = await DeviceAsync(host, admin, "antenna_live");
        var (encoder, _) = await DeviceAsync(host, admin, "encoder");

        foreach (var path in new[] { List, Audio(0, 60) })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client().GetAsync(path)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync(path)).StatusCode); // Session ignorée.
            Assert.Equal(HttpStatusCode.Forbidden, (await encoder.GetAsync(path, Token)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/devices/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await studio.GetAsync(List, Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await studio.GetAsync(Audio(0, 60), Token)).StatusCode);
    }

    [Fact]
    public async Task Periods_are_checked()
    {
        await using var host = await PortalHost.StartAsync();
        var (studio, _) = await StudioAsync(host);

        foreach (var path in new[]
        {
            $"{List}?from={Text(0)}", $"{List}?to={Text(0)}", $"{List}?{Period(0, 3601)}", $"{List}?{Period(60, 60)}",
            $"{List}?from=hier&to={Text(0)}", $"{List}?from=0001-01-01T00:00:00Z&to=0001-01-01T00:30:00Z",
            Audio(0, 3601), Audio(120, 60), $"{List}/audio", $"{List}/audio?from={Text(0)}",
        })
        {
            var response = await studio.GetAsync(path, Token);
            Assert.Equal((path, HttpStatusCode.BadRequest), (path, response.StatusCode));
            Assert.Equal(ApiErrors.InvalidRequest, await PortalClient.CodeAsync(response));
        }

        var empty = await JsonAsync(studio, $"{List}?{Period(0, 3600)}");
        Assert.Equal(1, empty.GetProperty("version").GetInt32());
        Assert.Equal(JsonValueKind.Null, empty.GetProperty("oldest").ValueKind);
        Assert.Equal(JsonValueKind.Null, empty.GetProperty("newest").ValueKind);
        Assert.Empty(empty.GetProperty("spans").EnumerateArray());
    }

    [Fact]
    public async Task Every_span_plays_and_gaps_keep_their_cause()
    {
        await using var host = await PortalHost.StartAsync();
        var (studio, _) = await StudioAsync(host);
        await WriteAsync(host, 0, 600);
        await WriteAsync(host, 630, 900);
        await WriteAsync(host, 900.3, 1200, open: true); // Fichier en cours.
        await GapAsync(host, 600, 630, ArchiveGapCause.Stream);
        await GapAsync(host, 700, 760, ArchiveGapCause.Fallback);
        await GapAsync(host, 1200, null, ArchiveGapCause.Stream);

        var view = await JsonAsync(studio, $"{List}?{Period(60, 3000)}");

        var spans = view.GetProperty("spans").EnumerateArray()
            .Select(s => (Start: s.GetProperty("start").GetString()!, End: s.GetProperty("end").GetString()!))
            .ToList();
        Assert.Equal(2, spans.Count);
        Assert.Equal("2026-06-10T14:01:00.000Z", spans[0].Start);
        Assert.StartsWith("2026-06-10T14:09:59.", spans[0].End, StringComparison.Ordinal);
        Assert.Equal("2026-06-10T14:10:30.000Z", spans[1].Start); // Le repli ne coupe pas.
        Assert.StartsWith("2026-06-10T14:19:58.", spans[1].End, StringComparison.Ordinal); // 1 s de retrait.
        Assert.Equal(spans[1].End, view.GetProperty("newest").GetString());
        Assert.Equal("2026-06-10T14:00:00.000Z", view.GetProperty("oldest").GetString());

        var gaps = view.GetProperty("gaps").EnumerateArray().ToList();
        Assert.Equal(["stream", "fallback", "stream"], gaps.Select(g => g.GetProperty("cause").GetString()));
        Assert.Equal("2026-06-10T14:10:00.000Z", gaps[0].GetProperty("start").GetString());
        Assert.Equal(JsonValueKind.Null, gaps[2].GetProperty("end").ValueKind);

        foreach (var (start, end) in spans)
        {
            var sound = await studio.GetAsync($"{List}/audio?from={start}&to={end}", Token);
            Assert.Equal(HttpStatusCode.OK, sound.StatusCode);
            Assert.Equal("audio/mpeg", sound.Content.Headers.ContentType!.MediaType);
            Assert.True(sound.Content.Headers.ContentLength > 0);
            Assert.True(sound.Headers.CacheControl is { Private: true, NoStore: true });
        }

        var crossing = await studio.GetAsync(Audio(590, 640), Token);
        Assert.Equal(HttpStatusCode.Conflict, crossing.StatusCode);
        Assert.Equal(ApiErrors.ArchiveGap, await PortalClient.CodeAsync(crossing));

        var whole = await JsonAsync(studio, List);
        Assert.Empty(whole.GetProperty("spans").EnumerateArray());
        Assert.Empty(whole.GetProperty("gaps").EnumerateArray());
    }

    [Fact]
    public async Task Each_period_heard_is_audited_once()
    {
        await using var host = await PortalHost.StartAsync();
        var (studio, id) = await StudioAsync(host);
        await WriteAsync(host, 0, 600);

        await studio.GetAsync(Audio(0, 60), Token);
        using var seek = new HttpRequestMessage(HttpMethod.Get, Audio(0, 60));
        seek.Headers.Range = new RangeHeaderValue(1000, 1999);
        var part = await studio.SendAsync(seek, Token);
        await studio.GetAsync(Audio(60, 120), Token);
        await studio.GetAsync(Audio(590, 700), Token); // Refusée : rien à inscrire.

        Assert.Equal(HttpStatusCode.PartialContent, part.StatusCode);
        Assert.Equal(1000, part.Content.Headers.ContentLength);
        await host.WithDbAsync(async db =>
        {
            var entries = await db.AuditEntries.Where(e => e.Action == AuditActions.ArchiveListened)
                .OrderBy(e => e.ObjectLabel).ToListAsync(Token);
            Assert.Equal(2, entries.Count);
            Assert.Equal((id, "Studio antenna_live"), (entries[0].ActorId, entries[0].ActorName));
            Assert.Equal("2026-06-10T14:00:00.000Z / 2026-06-10T14:01:00.000Z", entries[0].ObjectLabel);
        });

        host.Time.Now += TimeSpan.FromMinutes(11);
        await studio.GetAsync(Audio(0, 60), Token);
        await host.WithDbAsync(async db => Assert.Equal(
            3, await db.AuditEntries.CountAsync(e => e.Action == AuditActions.ArchiveListened, Token)));
    }

    [Fact]
    public async Task Another_station_stays_invisible()
    {
        await using var host = await PortalHost.StartAsync();
        var (studio, _) = await StudioAsync(host);
        var other = Guid.Empty;
        await host.WithDbAsync(async db =>
        {
            var station = new Core.Station { Name = "Autre", TimeZone = "Europe/Paris", Language = "fr" };
            db.Stations.Add(station);
            await db.SaveChangesAsync(Token);
            other = station.Id;
        });
        await WriteAsync(host, 0, 600, station: other);
        await GapAsync(host, 600, 630, ArchiveGapCause.Stream, other);

        var view = await JsonAsync(studio, $"{List}?{Period(0, 3600)}");

        Assert.Equal(JsonValueKind.Null, view.GetProperty("oldest").ValueKind);
        Assert.Empty(view.GetProperty("spans").EnumerateArray());
        Assert.Empty(view.GetProperty("gaps").EnumerateArray());
        Assert.Equal(HttpStatusCode.Conflict, (await studio.GetAsync(Audio(0, 60), Token)).StatusCode);
    }

    private static string Text(double seconds) => $"{_two.AddSeconds(seconds):yyyy-MM-ddTHH:mm:ss.fffZ}";

    private static string Period(double from, double to) => $"from={Text(from)}&to={Text(to)}";

    private static string Audio(double from, double to) => $"{List}/audio?{Period(from, to)}";

    private static async Task<JsonElement> JsonAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(path, Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl is { Private: true, NoStore: true });
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token));
        return json.RootElement.Clone();
    }

    /// <summary>L'heure est réglée avant la connexion : le code de l'admin doit rester récent.</summary>
    private static Task<(PortalClient Client, Guid Id)> AdminAsync(PortalHost host)
    {
        host.Time.Now = _two.AddHours(1);
        return host.AdminAsync();
    }

    private static async Task<(HttpClient Client, Guid Id)> StudioAsync(PortalHost host)
    {
        var (admin, _) = await AdminAsync(host);
        return await DeviceAsync(host, admin, "antenna_live");
    }

    private static async Task<(HttpClient Client, Guid Id)> DeviceAsync(PortalHost host, PortalClient admin, string kind)
    {
        var created = await admin.PostAsync("/api/devices", new { name = $"Studio {kind}", kind });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var device = JsonDocument.Parse(await created.Content.ReadAsStringAsync(Token));
        var code = device.RootElement.GetProperty("code").GetString();
        var paired = await host.Client().PostAsync("/api/studio/v1/pair", new { code });
        using var body = JsonDocument.Parse(await paired.Content.ReadAsStringAsync(Token));
        var client = host.Raw();
        client.DefaultRequestHeaders.Authorization =
            new("Bearer", body.RootElement.GetProperty("token").GetString());
        return (client, body.RootElement.GetProperty("deviceId").GetGuid());
    }

    private static async Task<Guid> StationAsync(PortalHost host)
    {
        var id = Guid.Empty;
        await host.WithDbAsync(async db =>
            id = await db.Stations.OrderBy(s => s.CreatedAt).Select(s => s.Id).FirstAsync(Token));
        return id;
    }

    private static async Task GapAsync(PortalHost host, double from, double? to, string cause, Guid? station = null)
    {
        var id = station ?? await StationAsync(host);
        await host.WithDbAsync(async db =>
        {
            db.ArchiveGaps.Add(new()
            {
                StationId = id,
                StartedAt = _two.AddSeconds(from),
                EndedAt = to is { } end ? _two.AddSeconds(end) : null,
                Cause = cause,
            });
            await db.SaveChangesAsync(Token);
        });
    }

    /// <summary>Un fichier de trames muettes, avec sa ligne.</summary>
    private static async Task WriteAsync(
        PortalHost host, double from, double to, bool open = false, Guid? station = null)
    {
        var id = station ?? await StationAsync(host);
        var frame = new byte[FrameLength];
        (frame[0], frame[1], frame[2]) = (0xFF, 0xFB, 0x90);
        var count = (int)((to - from) / FrameSeconds);
        var start = _two.AddSeconds(from);
        await using (var file = File.Create(host.Services.GetRequiredService<ArchiveStorage>().PathOf(start)))
        {
            for (var i = 0; i < count; i++)
            {
                await file.WriteAsync(frame, Token);
            }
        }

        await host.WithDbAsync(async db =>
        {
            db.ArchiveHours.Add(new()
            {
                StationId = id,
                StartedAt = start,
                DurationMs = (long)(count * FrameSeconds * 1000),
                Sha256 = open ? null : new string('0', 64),
            });
            await db.SaveChangesAsync(Token);
        });
    }
}
