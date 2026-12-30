using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Schedules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using World = AzuraPortail.Api.Tests.RecordingTests.World;

namespace AzuraPortail.Api.Tests.Devices;

/// <summary>
/// Émissions reçues d'AntennaLive (PAD-03). Même décor que <see cref="RecordingTests"/> : mercredi 10 juin 2026, créneau
/// « enregistré » le 17 à 05:00 UTC, figé à 04:00.
/// </summary>
public sealed class StudioRecordingTests
{
    private const string Root = "/api/studio/v1/recordings";
    private const string Portal = "/api/recorded-shows";
    private const string Date = "2026-06-17";

    private static readonly DateTimeOffset _start = new(2026, 6, 17, 5, 0, 0, TimeSpan.Zero);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Only_a_paired_antenna_live_enters()
    {
        await using var world = await World.StartAsync();
        var admin = await AdminAsync(world);
        var (studio, device) = await DeviceAsync(world, admin, "antenna_live");
        var (encoder, _) = await DeviceAsync(world, admin, "encoder");
        var id = Guid.NewGuid();
        var part = $"{Root}/{id}/parts/{Guid.NewGuid()}/upload";
        (HttpMethod Method, string Path)[] routes =
        [
            (HttpMethod.Get, Root), (HttpMethod.Get, $"{Root}/{id}"), (HttpMethod.Put, $"{Root}/{id}"),
            (HttpMethod.Delete, $"{Root}/{id}"), (HttpMethod.Post, part), (HttpMethod.Put, $"{part}?offset=0"),
            (HttpMethod.Post, $"{part}/complete"),
        ];

        foreach (var (method, path) in routes)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await CallAsync(world.Host.Raw(), method, path));
            Assert.Equal(HttpStatusCode.Forbidden, await CallAsync(encoder, method, path));
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync(Root)).StatusCode); // Session ignorée.
        Assert.Equal(HttpStatusCode.OK, (await studio.GetAsync(Root, Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/devices/{device}")).StatusCode);
        foreach (var (method, path) in routes)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await CallAsync(studio, method, path));
        }

        static async Task<HttpStatusCode> CallAsync(HttpClient client, HttpMethod method, string path)
        {
            using var request = new HttpRequestMessage(method, path);
            if (method == HttpMethod.Put)
            {
                request.Content = JsonContent.Create(new { });
            }

            return (await client.SendAsync(request, Token)).StatusCode;
        }
    }

    [Fact]
    public async Task A_show_is_found_declared_sent_and_followed()
    {
        await using var world = await World.StartAsync();
        var host = await world.UserAsync("anim@example.test", new Grant(Role.Host, world.Show));
        var (studio, device) = await StudioAsync(world);
        await world.AddScreenAsync(_start.AddMinutes(2));

        // Aucun conducteur n'a été ouvert dans le portail : le créneau se trouve quand même.
        var slot = await SlotAsync(studio);
        Assert.Equal(world.Key, slot.GetProperty("blockKey").GetGuid());
        Assert.Equal("2026-06-17T04:00:00+00:00", slot.GetProperty("frozenAt").GetString());
        Assert.Equal(JsonValueKind.Null, slot.GetProperty("recordingId").ValueKind);

        var (id, first, second) = (Guid.NewGuid(), new Sent(await RecordingTests.ToneAsync("mp3", 3)), new Sent(await RecordingTests.ToneAsync("wav", 2)));
        var body = Body(world, first, second);
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(studio, id, body)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(studio, id, body)).StatusCode);
        Assert.Equal("uploading", (await ViewAsync(studio, id)).GetProperty("status").GetString());
        await UploadAsync(studio, id, first);
        await UploadAsync(studio, id, second);
        Assert.Equal("analyzing", (await ViewAsync(studio, id)).GetProperty("status").GetString());

        // La réponse d'avant a pu se perdre : refaire la fin est sans effet.
        Assert.Equal(HttpStatusCode.NoContent, (await studio.PostAsync($"{Path(id, first)}/complete", null, Token)).StatusCode);
        var again = await JsonAsync(await studio.PostAsync(Path(id, first), null, Token));
        Assert.Equal(first.File.Length, again.GetProperty("received").GetInt64());
        await world.Host.RunJobsAsync();

        var view = await ViewAsync(studio, id);
        Assert.Equal(("ready", "waiting", "Matinale"), (view.GetProperty("status").GetString(),
            view.GetProperty("air").GetString(), view.GetProperty("title").GetString()));
        Assert.Equal(["ready", "ready"], view.GetProperty("parts").EnumerateArray().Select(p => p.GetProperty("status").GetString()));
        Assert.Equal("2026-06-17T05:00:00+00:00", view.GetProperty("parts")[0].GetProperty("expectedAt").GetString());
        Assert.Equal(id, (await SlotAsync(studio)).GetProperty("recordingId").GetGuid());

        using var cached = new HttpRequestMessage(HttpMethod.Get, $"{Root}/{id}");
        cached.Headers.IfNoneMatch.Add((await studio.GetAsync($"{Root}/{id}", Token)).Headers.ETag!);
        Assert.Equal(HttpStatusCode.NotModified, (await studio.SendAsync(cached, Token)).StatusCode);

        // Le portail la voit, avec ses titres, et l'équipe n'a été prévenue qu'une fois.
        var seen = await host.JsonAsync($"{Portal}/{id}");
        Assert.True(seen.GetProperty("fromStudio").GetBoolean());
        Assert.Equal("Été indien", seen.GetProperty("parts")[0].GetProperty("tracks")[0].GetProperty("title").GetString());
        await world.Host.WithDbAsync(async db =>
        {
            Assert.Equal(["recording.received", "recording.received"], // L'animateur et la responsable.
                (await db.Notifications.ToListAsync(Token)).Select(n => n.Type).Where(t => t.StartsWith("recording", StringComparison.Ordinal)));
            Assert.All(await db.AudioAssets.ToListAsync(Token), a => Assert.True(
                a is { Kind: AudioKind.Recorded, ShowId: null, OwnerId: null } && a.DeviceId == device));
            var entry = await db.AuditEntries.SingleAsync(e => e.Action == "recording.created", Token);
            Assert.Equal((device, "Studio antenna_live"), (entry.ActorId, entry.ActorName));
            var track = await db.RecordingTracks.SingleAsync(Token);
            Assert.Equal((214_000, "FRZ037500120"), (track.DurationMs, track.Isrc));
        });

        // Un titre déplacé dans le portail garde la durée et l'ISRC du studio.
        Assert.Equal(HttpStatusCode.NoContent, (await host.PutAsync($"{Portal}/{id}/parts/{first.Id}/tracks", new
        {
            tracks = new[] { new { offsetMs = 1500, title = "Été indien", artist = "Joe Dassin" } },
        })).StatusCode);
        await world.Host.WithDbAsync(async db => Assert.Equal(
            (1500, 214_000), await db.RecordingTracks.Select(t => new ValueTuple<int, int?>(t.OffsetMs, t.DurationMs)).SingleAsync(Token)));
    }

    [Fact]
    public async Task A_cut_upload_resumes_even_after_a_new_pairing()
    {
        await using var world = await World.StartAsync();
        var admin = await AdminAsync(world);
        var (studio, device) = await DeviceAsync(world, admin, "antenna_live");
        var id = Guid.NewGuid();
        var part = new Sent(await RecordingTests.ToneAsync("wav", 40));
        Assert.True(part.File.Length > AudioRules.ChunkBytes);
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(studio, id, Body(world, part))).StatusCode);
        Assert.Equal(0, (await JsonAsync(await studio.PostAsync(Path(id, part), null, Token))).GetProperty("received").GetInt64());

        await RefusedAsync(HttpStatusCode.Conflict, "upload_corrupted", ChunkAsync(studio, id, part, 0, new string('0', 64)));
        await RefusedAsync(HttpStatusCode.Conflict, "upload_offset", ChunkAsync(studio, id, part, 1));
        Assert.Equal(HttpStatusCode.OK, (await ChunkAsync(studio, id, part, 0)).StatusCode);
        await RefusedAsync(HttpStatusCode.Conflict, "upload_incomplete", studio.PostAsync($"{Path(id, part)}/complete", null, Token));

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/devices/{device}")).StatusCode);
        var (renewed, _) = await DeviceAsync(world, admin, "antenna_live");
        var resumed = await JsonAsync(await renewed.PostAsync(Path(id, part), null, Token));
        Assert.Equal(AudioRules.ChunkBytes, resumed.GetProperty("received").GetInt64());
        Assert.Equal(HttpStatusCode.OK, (await ChunkAsync(renewed, id, part, AudioRules.ChunkBytes)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await renewed.PostAsync($"{Path(id, part)}/complete", null, Token)).StatusCode);
    }

    [Fact]
    public async Task A_file_other_than_the_declared_one_never_becomes_a_part()
    {
        await using var world = await World.StartAsync();
        var (studio, _) = await StudioAsync(world);
        var id = Guid.NewGuid();
        var part = new Sent(await RecordingTests.ToneAsync("mp3", 2));
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(studio, id, Body(world, part))).StatusCode);
        var other = part with { File = [.. part.File.Reverse()] };
        await studio.PostAsync(Path(id, part), null, Token);
        Assert.Equal(HttpStatusCode.OK, (await ChunkAsync(studio, id, other, 0)).StatusCode);
        await RefusedAsync(HttpStatusCode.Conflict, "upload_mismatch", studio.PostAsync($"{Path(id, part)}/complete", null, Token));
        await world.Host.WithDbAsync(async db =>
        {
            Assert.Empty(await db.AudioAssets.ToListAsync(Token));
            Assert.Empty(await db.AudioUploads.ToListAsync(Token));
        });

        // Il repart du début.
        Assert.Equal(0, (await JsonAsync(await studio.PostAsync(Path(id, part), null, Token))).GetProperty("received").GetInt64());

        // Bien reçu, mais ce n'est pas du son : l'analyse le refuse, comme tout dépôt.
        var fake = new Sent("pas du son"u8.ToArray()) { Id = part.Id };
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(studio, id, Body(world, fake))).StatusCode);
        await UploadAsync(studio, id, fake);
        await world.Host.RunJobsAsync();
        var view = await ViewAsync(studio, id);
        Assert.Equal("rejected", view.GetProperty("status").GetString());
        Assert.Equal(["not_audio"], view.GetProperty("parts")[0].GetProperty("problems").EnumerateArray().Select(p => p.GetString()));
    }

    [Fact]
    public async Task A_new_declaration_keeps_unchanged_parts_and_overrides_the_portal()
    {
        await using var world = await World.StartAsync();
        var host = await world.UserAsync("anim@example.test", new Grant(Role.Host, world.Show));
        var (studio, _) = await StudioAsync(world);
        var id = Guid.NewGuid();
        var (kept, replaced) = (new Sent(await RecordingTests.ToneAsync("mp3", 2)), new Sent(await RecordingTests.ToneAsync("mp3", 3)));
        var body = Body(world, kept, replaced);
        await PutAsync(studio, id, body);
        await UploadAsync(studio, id, kept);
        await UploadAsync(studio, id, replaced);
        await world.Host.RunJobsAsync();

        // Changement dans le portail : un renvoi identique n'y touche pas.
        Assert.Equal(HttpStatusCode.NoContent, (await host.PutAsync($"{Portal}/{id}", new { title = "Du portail" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(studio, id, body)).StatusCode);
        Assert.Equal("Du portail", (await ViewAsync(studio, id)).GetProperty("title").GetString());

        // Ordre inversé et second fichier refait : seul lui est à renvoyer.
        var redone = replaced with { File = await RecordingTests.ToneAsync("mp3", 4) };
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(studio, id, Body(world, redone, kept))).StatusCode);
        var parts = (await ViewAsync(studio, id)).GetProperty("parts");
        Assert.Equal([(redone.Id, "uploading"), (kept.Id, "ready")], parts.EnumerateArray()
            .Select(p => (p.GetProperty("partId").GetGuid(), p.GetProperty("status").GetString())));

        // Une partie en moins.
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(studio, id, Body(world, kept))).StatusCode);
        Assert.Equal("ready", (await ViewAsync(studio, id)).GetProperty("status").GetString());
        await RefusedAsync(HttpStatusCode.NotFound, "not_found", studio.PostAsync(Path(id, redone), null, Token));
    }

    [Fact]
    public async Task A_show_deposited_by_hand_is_only_replaced_by_name()
    {
        await using var world = await World.StartAsync();
        var host = await world.UserAsync("anim@example.test", new Grant(Role.Host, world.Show));
        var (studio, _) = await StudioAsync(world);
        var byHand = await world.CreateAsync(host);
        var part = new Sent(await RecordingTests.ToneAsync("mp3", 2));

        // Introuvable pour le studio, quelle que soit la route.
        await RefusedAsync(HttpStatusCode.NotFound, "not_found", studio.GetAsync($"{Root}/{byHand}", Token));
        await RefusedAsync(HttpStatusCode.NotFound, "not_found", studio.DeleteAsync($"{Root}/{byHand}", Token));
        await RefusedAsync(HttpStatusCode.Conflict, "slot_taken", PutAsync(studio, byHand, Body(world, part)));
        var slot = await SlotAsync(studio);
        Assert.Equal((byHand, false), (slot.GetProperty("recordingId").GetGuid(), slot.GetProperty("fromStudio").GetBoolean()));

        var id = Guid.NewGuid();
        var taken = await PutAsync(studio, id, Body(world, part));
        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        var problem = await JsonAsync(taken);
        Assert.Equal(("slot_taken", byHand), (problem.GetProperty("code").GetString(), problem.GetProperty("recordingId").GetGuid()));
        await RefusedAsync(HttpStatusCode.Conflict, "slot_taken", PutAsync(studio, id, Body(world, part, replaces: Guid.NewGuid())));

        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(studio, id, Body(world, part, replaces: byHand))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(studio, id, Body(world, part, replaces: byHand))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await host.GetAsync($"{Portal}/{byHand}")).StatusCode);
        await world.Host.WithDbAsync(async db =>
        {
            Assert.Equal(2, await db.Notifications.CountAsync(n => n.Type == "recording.replaced", Token));
            Assert.False(await db.Notifications.AnyAsync(n => n.Type == "recording.received", Token));
        });

        Assert.Equal(HttpStatusCode.NoContent, (await studio.DeleteAsync($"{Root}/{id}", Token)).StatusCode);
        await RefusedAsync(HttpStatusCode.NotFound, "not_found", studio.DeleteAsync($"{Root}/{id}", Token));
        Assert.Equal(JsonValueKind.Null, (await SlotAsync(studio)).GetProperty("recordingId").ValueKind);
    }

    [Fact]
    public async Task Nothing_changes_once_frozen_except_an_identical_resend()
    {
        await using var world = await World.StartAsync();
        var (studio, _) = await StudioAsync(world);
        var id = Guid.NewGuid();
        var (done, late) = (new Sent(await RecordingTests.ToneAsync("mp3", 2)), new Sent(await RecordingTests.ToneAsync("mp3", 3)));
        var body = Body(world, done, late);
        await PutAsync(studio, id, body);
        await UploadAsync(studio, id, done);
        await studio.PostAsync(Path(id, late), null, Token);
        Assert.Equal(HttpStatusCode.OK, (await ChunkAsync(studio, id, late, 0)).StatusCode);

        world.Host.Time.Now = _start.AddHours(-1);

        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(studio, id, body)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await studio.PostAsync($"{Path(id, done)}/complete", null, Token)).StatusCode);
        await RefusedAsync(HttpStatusCode.Conflict, "recording_frozen", studio.PostAsync($"{Path(id, late)}/complete", null, Token));
        await RefusedAsync(HttpStatusCode.Conflict, "recording_frozen", studio.PostAsync(Path(id, late), null, Token));
        await RefusedAsync(HttpStatusCode.Conflict, "recording_frozen", PutAsync(studio, id, Body(world, done)));
        await RefusedAsync(HttpStatusCode.Conflict, "recording_frozen", studio.DeleteAsync($"{Root}/{id}", Token));
        await RefusedAsync(HttpStatusCode.Conflict, "recording_frozen",
            PutAsync(studio, Guid.NewGuid(), Body(world, done with { Id = Guid.NewGuid() })));
        Assert.True((await ViewAsync(studio, id)).GetProperty("frozen").GetBoolean());
    }

    /// <summary>Nuit du 24 au 25 octobre : créneau à 3 h, gel au second passage de 2 h. Il suit l'instant réel.</summary>
    [Fact]
    public async Task The_freeze_follows_the_real_instant_on_a_clock_change_night()
    {
        await using var world = await World.StartAsync();
        var (studio, _) = await StudioAsync(world);
        world.Host.Time.Now = new(2026, 10, 20, 12, 0, 0, TimeSpan.Zero);
        await world.PublishAsync(new TemplateSlot
        {
            StationId = Guid.Empty,
            Key = world.Key,
            Day = DayOfWeek.Sunday,
            Time = new(3, 0),
            DurationMinutes = 60,
            Kind = ScheduleKind.Recorded,
            ShowId = world.Show,
        });
        var part = new Sent(await RecordingTests.ToneAsync("mp3", 2));

        var slots = await JsonAsync(await studio.GetAsync(Root, Token));
        var slot = slots.GetProperty("slots").EnumerateArray().Single(s => s.GetProperty("date").GetString() == "2026-10-25");
        Assert.Equal("2026-10-25T01:00:00+00:00", slot.GetProperty("frozenAt").GetString());
        world.Host.Time.Now = new(2026, 10, 25, 0, 59, 0, TimeSpan.Zero);
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(studio, Guid.NewGuid(), Body(world, "2026-10-25", null, part))).StatusCode);
    }

    [Fact]
    public async Task Wrong_declarations_leave_nothing()
    {
        await using var world = await World.StartAsync();
        var (studio, _) = await StudioAsync(world);
        var good = Part(new Sent([1, 2, 3]), 0);
        (string Why, object Body, HttpStatusCode Status, string Code)[] cases =
        [
            ("vide", new { date = Date, blockKey = world.Key, parts = Array.Empty<object>() }, HttpStatusCode.BadRequest, "invalid_request"),
            ("rien", new { }, HttpStatusCode.BadRequest, "invalid_request"),
            ("partie nulle", With(null!), HttpStatusCode.BadRequest, "invalid_request"),
            ("trou", With(good, Part(new Sent([1]), 2)), HttpStatusCode.BadRequest, "invalid_request"),
            ("doublon", With(good, Part(new Sent([1]) { Id = (Guid)good["partId"]! }, 1)), HttpStatusCode.BadRequest, "invalid_request"),
            ("21 parties", With([.. Enumerable.Range(0, 21).Select(i => Part(new Sent([1]), i))]), HttpStatusCode.BadRequest, "invalid_request"),
            ("empreinte", With(But("sha256", "abc")), HttpStatusCode.BadRequest, "invalid_request"),
            ("nom", With(But("fileName", "a\nb.mp3")), HttpStatusCode.BadRequest, "invalid_request"),
            ("durée", With(But("durationMs", 10_800_001)), HttpStatusCode.BadRequest, "invalid_request"),
            ("titre hors de la partie", With(But("tracks", new[] { new { offsetMs = 600_000, title = "Loin" } })), HttpStatusCode.BadRequest, "invalid_request"),
            ("titre nul", With(But("tracks", new object?[] { null })), HttpStatusCode.BadRequest, "invalid_request"),
            ("trop gros", With(But("size", AudioRules.MaxSizeBytes + 1)), HttpStatusCode.BadRequest, "audio_too_large"),
            ("créneau", new { date = Date, blockKey = Guid.NewGuid(), parts = new[] { good } }, HttpStatusCode.NotFound, "not_found"),
            ("trop loin", new { date = "2026-08-05", blockKey = world.Key, parts = new[] { good } }, HttpStatusCode.NotFound, "not_found"),
        ];
        foreach (var (why, body, status, code) in cases)
        {
            var response = await PutAsync(studio, Guid.NewGuid(), body);
            Assert.Equal((why, status, code), (why, response.StatusCode, await PortalClient.CodeAsync(response)));
        }

        await world.Host.WithDbAsync(async db => Assert.False(await db.Recordings.AnyAsync(Token)));

        // Un titre trop long est coupé, pas refusé.
        var longTitle = With(But("tracks", new[] { new { offsetMs = 0, title = new string('a', 500) } }));
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(studio, Guid.NewGuid(), longTitle)).StatusCode);
        await world.Host.WithDbAsync(async db => Assert.Equal(200, (await db.RecordingTracks.SingleAsync(Token)).Title.Length));

        object With(params Dictionary<string, object?>[] parts) => new { date = Date, blockKey = world.Key, parts };

        Dictionary<string, object?> But(string field, object value) => new(good) { [field] = value };
    }

    [Fact]
    public async Task A_part_of_another_show_cannot_be_taken_over()
    {
        await using var world = await World.StartAsync();
        var (studio, _) = await StudioAsync(world);
        var part = new Sent([1, 2, 3]);
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(studio, Guid.NewGuid(), Body(world, part))).StatusCode);
        world.Host.Time.Now = _start.AddDays(-1); // Le mercredi suivant devient visible.

        await RefusedAsync(HttpStatusCode.BadRequest, "invalid_request",
            PutAsync(studio, Guid.NewGuid(), Body(world, "2026-06-24", null, part)));
    }

    [Theory]
    [InlineData("ck_audio_asset_owner", "update audio_asset set device_id = null")]
    [InlineData("ck_audio_asset_owner", "update audio_asset set owner_id = (select id from app_user limit 1)")]
    [InlineData("ck_recording_part_declared", "update recording_part set declared_sha256 = null")]
    [InlineData("ck_recording_track_duration", "update recording_track set duration_ms = 0")]
    public async Task The_database_refuses_what_makes_no_sense(string constraint, string sql)
    {
        await using var world = await World.StartAsync();
        var (studio, _) = await StudioAsync(world);
        var (id, part) = (Guid.NewGuid(), new Sent([1, 2, 3]));
        await PutAsync(studio, id, Body(world, part));
        await UploadAsync(studio, id, part);

        await world.Host.WithDbAsync(async db => Assert.Equal(constraint, (await Assert.ThrowsAsync<Npgsql.PostgresException>(
            () => db.Database.ExecuteSqlRawAsync(sql, Token))).ConstraintName));
    }

    private sealed record Sent(byte[] File)
    {
        public Guid Id { get; init; } = Guid.NewGuid();
    }

    private static object Body(World world, params Sent[] parts) => Body(world, Date, null, parts);

    private static object Body(World world, Sent part, Guid replaces) => Body(world, Date, replaces, part);

    private static object Body(World world, string date, Guid? replaces, params Sent[] parts) => new
    {
        date,
        blockKey = world.Key,
        replaces,
        parts = parts.Select(Part),
    };

    private static Dictionary<string, object?> Part(Sent part, int position) => new()
    {
        ["partId"] = part.Id,
        ["position"] = position,
        ["fileName"] = $"Partie {position + 1}.mp3",
        ["size"] = part.File.Length,
        ["sha256"] = RecordingTests.Hash(part.File),
        ["durationMs"] = 600_000,
        ["adBreakAfter"] = true,
        ["tracks"] = position > 0 ? [] : new[]
        {
            new { offsetMs = 1000, title = "Été indien", artist = "Joe Dassin", durationMs = 214_000, isrc = "FR-Z03-75-00120" },
        },
    };

    private static string Path(Guid id, Sent part) => $"{Root}/{id}/parts/{part.Id}/upload";

    private static Task<HttpResponseMessage> PutAsync(HttpClient studio, Guid id, object body) =>
        studio.PutAsJsonAsync($"{Root}/{id}", body, Token);

    private static async Task<HttpResponseMessage> ChunkAsync(
        HttpClient studio, Guid id, Sent part, int offset, string? hash = null)
    {
        var chunk = part.File[offset..Math.Min(offset + AudioRules.ChunkBytes, part.File.Length)];
        using var content = new ByteArrayContent(chunk);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var request = new HttpRequestMessage(HttpMethod.Put, $"{Path(id, part)}?offset={offset}") { Content = content };
        request.Headers.Add("X-Chunk-SHA256", hash ?? RecordingTests.Hash(chunk));
        return await studio.SendAsync(request, Token);
    }

    private static async Task UploadAsync(HttpClient studio, Guid id, Sent part)
    {
        Assert.Equal(HttpStatusCode.OK, (await studio.PostAsync(Path(id, part), null, Token)).StatusCode);
        for (var offset = 0; offset < part.File.Length; offset += AudioRules.ChunkBytes)
        {
            Assert.Equal(HttpStatusCode.OK, (await ChunkAsync(studio, id, part, offset)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await studio.PostAsync($"{Path(id, part)}/complete", null, Token)).StatusCode);
    }

    private static async Task RefusedAsync(HttpStatusCode status, string code, Task<HttpResponseMessage> call)
    {
        var response = await call;
        Assert.Equal((status, code), (response.StatusCode, await PortalClient.CodeAsync(response)));
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Token);

    private static async Task<JsonElement> ViewAsync(HttpClient studio, Guid id)
    {
        var response = await studio.GetAsync($"{Root}/{id}", Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await JsonAsync(response);
    }

    private static async Task<JsonElement> SlotAsync(HttpClient studio) =>
        (await JsonAsync(await studio.GetAsync(Root, Token))).GetProperty("slots").EnumerateArray()
            .Single(s => s.GetProperty("date").GetString() == Date);

    private static async Task<PortalClient> AdminAsync(World world) => (await world.Host.AdminAsync()).Client;

    private static async Task<(HttpClient Client, Guid Id)> StudioAsync(World world)
    {
        // Associé par le registre : pas d'administrateur de plus à prévenir.
        await using var scope = world.Host.Services.CreateAsyncScope();
        var devices = scope.ServiceProvider.GetRequiredService<Infrastructure.Devices.DeviceRegistry>();
        var (_, code) = await devices.CreateAsync("Studio antenna_live", Core.Devices.DeviceKind.AntennaLive, Token);
        return await PairAsync(world, code);
    }

    private static async Task<(HttpClient Client, Guid Id)> DeviceAsync(World world, PortalClient admin, string kind)
    {
        var created = await admin.PostAsync("/api/devices", new { name = $"Studio {kind}", kind });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return await PairAsync(world, (await JsonAsync(created)).GetProperty("code").GetString()!);
    }

    private static async Task<(HttpClient Client, Guid Id)> PairAsync(World world, string code)
    {
        var body = await JsonAsync(await world.Host.Client().PostAsync("/api/studio/v1/pair", new { code }));
        var client = world.Host.Raw();
        client.DefaultRequestHeaders.Authorization = new("Bearer", body.GetProperty("token").GetString());
        return (client, body.GetProperty("deviceId").GetGuid());
    }
}
