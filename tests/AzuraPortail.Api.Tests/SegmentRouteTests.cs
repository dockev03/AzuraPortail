using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Music;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AzuraPortail.Api.Tests;

/// <summary>Droits et forme des routes des chroniques. Le comportement est testé avec le moteur.</summary>
public sealed partial class SegmentRouteTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_segment_is_placed_seen_and_approved_by_the_right_people()
    {
        await using var host = await PortalHost.StartAsync();
        var show = await host.AddShowAsync("Météo");
        var other = await host.AddShowAsync("Nocturne");
        var author = await host.AddUserAsync("auteur@example.test", otp: false, new Grant(Role.Contributor, show));
        await host.AddUserAsync("ailleurs@example.test", otp: false, new Grant(Role.Contributor, other));
        await host.AddUserAsync("resp@example.test", otp: true, new Grant(Role.StationManager, null));
        var sound = await SoundAsync(host, show, author);
        var client = await host.SignInAsync("auteur@example.test");
        var stranger = await host.SignInAsync("ailleurs@example.test");
        var manager = await host.SignInAsync("resp@example.test");
        var request = new { showId = show, soundId = sound, date = "2026-06-11", time = "07:30:00" };

        var check = await client.PostAsync("/api/segments/check", request);
        var refused = await stranger.PostAsync("/api/segments", request);
        var created = await client.PostAsync("/api/segments", request);

        Assert.Equal("07:30:00", (await check.Content.ReadFromJsonAsync<JsonElement>(Token))
            .GetProperty("time").GetString());
        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("id").GetGuid();
        Assert.Empty((await stranger.JsonAsync("/api/segments")).EnumerateArray());
        var view = Assert.Single((await manager.JsonAsync("/api/segments")).EnumerateArray());
        Assert.Equal(("submitted", "07:30:00", true),
            (view.GetProperty("status").GetString(), view.GetProperty("time").GetString(),
                view.GetProperty("canApprove").GetBoolean()));
        var version = view.GetProperty("versionId").GetGuid();
        var own = await client.PostAsync($"/api/segments/{id}/approve", new { versionId = version });
        Assert.Equal(HttpStatusCode.NotFound, own.StatusCode);
        var stale = await manager.PostAsync($"/api/segments/{id}/approve", new { versionId = Guid.NewGuid() });
        Assert.Equal("segment_changed", await PortalClient.CodeAsync(stale));
        var approved = await manager.PostAsync($"/api/segments/{id}/approve", new { versionId = version });
        Assert.Equal(HttpStatusCode.NoContent, approved.StatusCode);
        Assert.Equal("approved", Assert.Single((await client.JsonAsync("/api/segments")).EnumerateArray())
            .GetProperty("status").GetString());

        // Le son supprimé par la route retire la chronique.
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/sounds/{sound}")).StatusCode);
        Assert.Equal("withdrawn", Assert.Single((await manager.JsonAsync("/api/segments")).EnumerateArray())
            .GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_busy_time_is_only_named_to_who_sees_its_show()
    {
        await using var host = await PortalHost.StartAsync();
        var show = await host.AddShowAsync("Météo");
        var other = await host.AddShowAsync("Nocturne");
        var author = await host.AddUserAsync("auteur@example.test", otp: false, new Grant(Role.Contributor, show));
        var stranger = await host.AddUserAsync("ailleurs@example.test", otp: false, new Grant(Role.Contributor, other));
        var sound = await SoundAsync(host, show, author);
        var theirs = await SoundAsync(host, other, stranger);
        var client = await host.SignInAsync("auteur@example.test");
        var elsewhere = await host.SignInAsync("ailleurs@example.test");
        var created = await client.PostAsync(
            "/api/segments", new { showId = show, soundId = sound, date = "2026-06-11", time = "07:30:00" });
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("id").GetGuid();
        var request = new { showId = other, soundId = theirs, date = "2026-06-11", time = "07:30:00" };

        var check = await elsewhere.PostAsync("/api/segments/check", request);
        var excluding = await elsewhere.PostAsync($"/api/segments/check?segmentId={id}", request);
        var own = await client.PostAsync(
            "/api/segments/check", new { showId = show, soundId = sound, date = "2026-06-11", time = "07:30:00" });

        var conflict = Assert.Single(
            (await check.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("conflicts").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, conflict.GetProperty("label").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, excluding.StatusCode);
        Assert.Equal("Météo", Assert.Single(
            (await own.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("conflicts").EnumerateArray())
            .GetProperty("label").GetString());
    }

    [Fact]
    public async Task Voice_track_is_scheduled_and_cancelled_by_its_author_without_review()
    {
        await using var host = await PortalHost.StartAsync();
        var show = await host.AddShowAsync("Interventions");
        var other = await host.AddShowAsync("Nocturne");
        var author = await host.AddUserAsync("voix@example.test", otp: false, new Grant(Role.Contributor, show));
        await host.AddUserAsync("ailleurs@example.test", otp: false, new Grant(Role.Contributor, other));
        var sound = await SoundAsync(host, show, author);
        var client = await host.SignInAsync("voix@example.test");
        var stranger = await host.SignInAsync("ailleurs@example.test");
        var request = new { soundId = sound, date = "2026-06-11", time = "07:30:00", validTo = "2026-06-18", days = new[] { "thursday" } };

        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsync("/api/voice-tracks", request)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/voice-tracks", request)).StatusCode);
        Assert.Empty((await client.JsonAsync("/api/segments")).EnumerateArray());
        Assert.Empty((await stranger.JsonAsync("/api/voice-tracks")).GetProperty("items").EnumerateArray());

        var voice = Assert.Single((await client.JsonAsync("/api/voice-tracks")).GetProperty("items").EnumerateArray());
        Assert.Equal("thursday", voice.GetProperty("days")[0].GetString());
        Assert.True(voice.GetProperty("canCancel").GetBoolean());
        var id = voice.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/voice-tracks/{id}")).StatusCode);
        voice = Assert.Single((await client.JsonAsync("/api/voice-tracks")).GetProperty("items").EnumerateArray());
        Assert.NotEqual(JsonValueKind.Null, voice.GetProperty("cancelledAt").ValueKind);
    }

    [Fact]
    public async Task A_chain_needs_the_show_and_the_library_and_is_logged()
    {
        await using var host = await PortalHost.StartAsync();
        var show = await host.AddShowAsync("Interventions");
        var other = await host.AddShowAsync("Nocturne");
        var contributor = await host.AddUserAsync("voix@example.test", otp: false, new Grant(Role.Contributor, show));
        var owner = await host.AddUserAsync("anim@example.test", otp: false, new Grant(Role.Host, show));
        await host.AddUserAsync("ailleurs@example.test", otp: false, new Grant(Role.Host, other));
        await host.AddUserAsync("musique@example.test", otp: false, new Grant(Role.MusicProgrammer, null));
        var (first, second, gone) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await host.WithDbAsync(async db =>
        {
            var station = await db.Stations.Select(s => s.Id).SingleAsync(Token);
            db.Tracks.AddRange(Song(first, 1), Song(second, 2), Song(gone, 3, retired: true));
            await db.SaveChangesAsync(Token);

            Track Song(Guid id, int number, bool retired = false) => new()
            {
                Id = id,
                StationId = station,
                AzuraCastId = number,
                MediaRef = $"titre-{number}",
                Path = $"{number}.mp3",
                Title = $"Titre {number}",
                Artist = "Groupe",
                LengthMs = 200_000,
                RetiredAt = retired ? new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero) : null,
            };
        });
        var voice = await host.SignInAsync("voix@example.test");
        var presenter = await host.SignInAsync("anim@example.test");
        var stranger = await host.SignInAsync("ailleurs@example.test");
        var programmer = await host.SignInAsync("musique@example.test");
        var sound = await SoundAsync(host, show, owner);
        var ownSound = await SoundAsync(host, show, contributor);

        // Le chroniqueur ne voit pas la bibliothèque ; les autres n'ont pas l'émission.
        await RefusedAsync(voice, Chain(ownSound, first, second), HttpStatusCode.Forbidden, "voice_track_songs_forbidden");
        await RefusedAsync(stranger, Chain(sound, first, second), HttpStatusCode.NotFound, "playout_not_found");
        await RefusedAsync(programmer, Chain(sound, first, second), HttpStatusCode.NotFound, "playout_not_found");
        await RefusedAsync(presenter, Chain(sound, first, null), HttpStatusCode.UnprocessableEntity, "voice_track_invalid");
        await RefusedAsync(presenter, Chain(sound, first, first), HttpStatusCode.UnprocessableEntity, "voice_track_invalid");
        await RefusedAsync(presenter, Chain(sound, first, gone), HttpStatusCode.UnprocessableEntity, "voice_track_song_unavailable");
        await RefusedAsync(presenter, Chain(sound, first, Guid.NewGuid()), HttpStatusCode.UnprocessableEntity, "voice_track_song_unavailable");
        Assert.False((await voice.JsonAsync("/api/voice-tracks")).GetProperty("canChain").GetBoolean());

        // Le calage ne donne aucun droit de plus, et la saisie des repères reste à la bibliothèque.
        var mix = new { voiceLeadMs = 1000, nextLeadMs = 0, musicDuckDb = -12 };
        await RefusedAsync(voice, Chain(ownSound, first, second, mix), HttpStatusCode.Forbidden, "voice_track_songs_forbidden");
        await RefusedAsync(stranger, Chain(sound, first, second, mix), HttpStatusCode.NotFound, "playout_not_found");
        await RefusedAsync(presenter, Chain(sound, first, second, new { voiceLeadMs = 200_001, nextLeadMs = 0, musicDuckDb = -12 }),
            HttpStatusCode.UnprocessableEntity, "voice_track_mix_invalid");
        Assert.Equal(HttpStatusCode.Forbidden, (await presenter.PutAsync(
            $"/api/music/tracks/{first}/cues", new { points = new { outroStartMs = 1000 }, seen = new { } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await voice.GetAsync($"/api/music/tracks/{first}/preview")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent,
            (await presenter.PostAsync("/api/voice-tracks", Chain(sound, first, second, mix))).StatusCode);
        var list = await presenter.JsonAsync("/api/voice-tracks");
        Assert.True(list.GetProperty("canChain").GetBoolean());
        var item = Assert.Single(list.GetProperty("items").EnumerateArray());
        Assert.Equal(("Groupe - Titre 1", "Groupe - Titre 2"),
            (item.GetProperty("previousSong").GetString(), item.GetProperty("nextSong").GetString()));
        Assert.Equal(1000, item.GetProperty("mix").GetProperty("voiceLeadMs").GetInt32());
        await host.WithDbAsync(async db =>
        {
            var entry = await db.AuditEntries.SingleAsync(e => e.Action == "voice_track.scheduled", Token);
            Assert.Equal(owner, entry.ActorId);
            Assert.Contains(first.ToString(), entry.After, StringComparison.Ordinal);
            Assert.Contains("voiceLeadMs", entry.After, StringComparison.OrdinalIgnoreCase);
        });

        static object Chain(Guid sound, Guid? previous, Guid? next, object? mix = null) => new
        {
            soundId = sound,
            date = "2026-06-11",
            time = "07:30:00",
            validTo = "2026-06-11",
            days = Array.Empty<string>(),
            previousTrackId = previous,
            nextTrackId = next,
            mix,
        };

        static async Task RefusedAsync(PortalClient client, object request, HttpStatusCode status, string code)
        {
            foreach (var path in (string[])["/api/voice-tracks/check", "/api/voice-tracks"])
            {
                var response = await client.PostAsync(path, request);
                Assert.Equal((status, code), (response.StatusCode, await PortalClient.CodeAsync(response)));
            }
        }
    }

    [Fact]
    public async Task Slots_belong_to_managers_and_policies_to_admins()
    {
        await using var host = await PortalHost.StartAsync();
        var show = await host.AddShowAsync("Météo");
        var user = await host.AddUserAsync("auteur@example.test", otp: false, new Grant(Role.Contributor, show));
        await host.AddUserAsync("resp@example.test", otp: true, new Grant(Role.StationManager, null));
        var client = await host.SignInAsync("auteur@example.test");
        var manager = await host.SignInAsync("resp@example.test");
        var (admin, _) = await host.AdminAsync();
        var slot = new { days = new[] { "monday", "friday" }, time = "07:30:00" };
        var policies = new { policies = new[] { new { userId = user, reviewMode = "direct", canApprove = false } } };

        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsync($"/api/shows/{show}/slots", slot)).StatusCode);
        Assert.Equal(HttpStatusCode.Created,
            (await manager.PostAsync($"/api/shows/{show}/slots", slot)).StatusCode);
        var listed = Assert.Single((await client.JsonAsync("/api/slots")).EnumerateArray());
        Assert.Equal("2026-06-12", listed.GetProperty("next")[0].GetString());
        var id = listed.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.DeleteAsync($"/api/slots/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await manager.DeleteAsync($"/api/slots/{id}")).StatusCode);
        Assert.Empty((await client.JsonAsync("/api/slots")).EnumerateArray());

        Assert.Equal(HttpStatusCode.Forbidden,
            (await manager.PutAsync($"/api/shows/{show}/policies", policies)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await admin.PutAsync($"/api/shows/{show}/policies", policies)).StatusCode);
        Assert.Equal("direct", Assert.Single((await admin.JsonAsync($"/api/shows/{show}/policies")).EnumerateArray())
            .GetProperty("reviewMode").GetString());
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
                Title = "Météo",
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
                OriginalName = "meteo.mp3",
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
