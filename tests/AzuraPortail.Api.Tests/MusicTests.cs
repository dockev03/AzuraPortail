using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Music;
using AzuraPortail.Core.Plays;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Music;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Api.Tests;

public sealed class MusicTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(Role.Host, true, false)]
    [InlineData(Role.StationManager, true, false)]
    [InlineData(Role.MusicProgrammer, true, true)]
    [InlineData(Role.Contributor, false, false)]
    [InlineData(Role.Editor, false, false)]
    [InlineData(Role.Sales, false, false)]
    public async Task Library_rights_follow_the_matrix(Role role, bool reads, bool writes)
    {
        await using var host = await PortalHost.StartAsync();
        await host.AddUserAsync("u@example.test", AccessMatrix.RequiresOtp(role), new Grant(role, null));
        var client = await host.SignInAsync("u@example.test");

        var list = await client.GetAsync("/api/music/tracks");
        var categories = await client.GetAsync("/api/music/categories");
        var create = await client.PostAsync("/api/music/categories", new { name = "Gold" });
        var sync = await client.PostAsync("/api/music/sync");

        var read = reads ? HttpStatusCode.OK : HttpStatusCode.Forbidden;
        Assert.Equal(read, list.StatusCode);
        Assert.Equal(read, categories.StatusCode);
        Assert.Equal(writes ? HttpStatusCode.OK : HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Equal(writes ? HttpStatusCode.Accepted : HttpStatusCode.Forbidden, sync.StatusCode);
    }

    [Theory]
    [InlineData(Role.Host, true, false, false)]
    [InlineData(Role.StationManager, true, false, true)]
    [InlineData(Role.MusicProgrammer, true, true, false)]
    [InlineData(Role.Contributor, false, false, false)]
    [InlineData(Role.Editor, false, false, false)]
    [InlineData(Role.Sales, false, false, false)]
    public async Task Playlist_and_quota_rights_follow_the_matrix(Role role, bool reads, bool writes, bool rules)
    {
        await using var host = await PortalHost.StartAsync(
            configure: services => services.AddSingleton<IAzuraCastClient>(new FakeLibrary()));
        await host.AdminAsync();
        await host.AddUserAsync("u@example.test", AccessMatrix.RequiresOtp(role), new Grant(role, null));
        var client = await host.SignInAsync("u@example.test");
        var id = Guid.CreateVersion7();
        var read = reads ? HttpStatusCode.OK : HttpStatusCode.Forbidden;

        Assert.Equal(read, (await client.GetAsync("/api/music/playlists")).StatusCode);
        Assert.Equal(read, (await client.GetAsync("/api/music/quota")).StatusCode);

        // Une écriture autorisée va jusqu'à la recherche de la playlist, ou jusqu'à AzuraCast.
        foreach (var response in new[]
        {
            await client.PostAsync("/api/music/playlists", new { name = "Gold", weight = 3 }),
            await client.PostAsync($"/api/music/playlists/{id}/attach"),
            await client.PutAsync($"/api/music/playlists/{id}/feed", new { categoryId = (Guid?)null }),
            await client.PutAsync($"/api/music/categories/{id}/quota", new { excluded = true }),
        })
        {
            Assert.Equal(writes, response.StatusCode != HttpStatusCode.Forbidden);
        }

        var slot = new { name = "Jour", days = 127, start = "06:30", end = "22:30", threshold = 40 };
        var create = await client.PostAsync("/api/music/quota/slots", slot);
        Assert.Equal(rules ? HttpStatusCode.OK : HttpStatusCode.Forbidden, create.StatusCode);
    }

    [Theory]
    [InlineData(Role.Host, true, false)]
    [InlineData(Role.StationManager, true, false)]
    [InlineData(Role.MusicProgrammer, true, true)]
    [InlineData(Role.Contributor, false, false)]
    [InlineData(Role.Editor, false, false)]
    [InlineData(Role.Sales, false, false)]
    public async Task Cue_rights_follow_the_matrix(Role role, bool reads, bool writes)
    {
        await using var host = await PortalHost.StartAsync();
        await host.AddUserAsync("u@example.test", AccessMatrix.RequiresOtp(role), new Grant(role, null));
        var client = await host.SignInAsync("u@example.test");
        var id = Guid.CreateVersion7();

        // Un titre inconnu : la réponse dit seulement si le droit est passé.
        foreach (var route in new[] { "cues", "peaks", "preview" })
        {
            Assert.Equal(reads ? HttpStatusCode.NotFound : HttpStatusCode.Forbidden,
                (await client.GetAsync($"/api/music/tracks/{id}/{route}")).StatusCode);
        }

        Assert.Equal(writes ? HttpStatusCode.NotFound : HttpStatusCode.Forbidden,
            (await client.PutAsync($"/api/music/tracks/{id}/cues", new { points = new { }, seen = new { } })).StatusCode);
    }

    [Fact]
    public async Task The_sound_of_a_title_is_prepared_then_served_in_parts()
    {
        await using var host = await PortalHost.StartAsync(
            configure: services => services.AddSingleton<IAzuraCastClient>(new FakeLibrary()));
        var (admin, _) = await host.AdminAsync();
        await admin.PostAsync("/api/music/sync");
        await host.RunJobsAsync();
        var id = (await admin.JsonAsync("/api/music/tracks")).GetProperty("items")[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Accepted, (await admin.GetAsync($"/api/music/tracks/{id}/peaks")).StatusCode);

        // AzuraCast ne répond pas : l'écran reste utilisable, en chiffres.
        await host.WithDbAsync(db => db.Jobs.Where(j => j.Type == PrepareLibrarySound.Type)
            .ExecuteUpdateAsync(set => set.SetProperty(j => j.MaxAttempts, 1), Token));
        await host.RunJobsAsync();
        var failed = await admin.GetAsync($"/api/music/tracks/{id}/peaks");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, failed.StatusCode);
        var sheet = await admin.JsonAsync($"/api/music/tracks/{id}/cues");
        Assert.Equal(("unreadable", "azuracast_unreachable"),
            (sheet.GetProperty("sound").GetString(), sheet.GetProperty("error").GetString()));

        // Préparé.
        await host.WithDbAsync(async db =>
        {
            var track = await db.Tracks.AsNoTracking().SingleAsync(t => t.Id == id, Token);
            var storage = host.Services.GetRequiredService<AudioStorage>();
            await File.WriteAllBytesAsync(storage.LibraryPath(id, track.LengthMs, ".mp3"), new byte[1000], Token);
            await File.WriteAllBytesAsync(storage.LibraryPath(id, track.LengthMs, ".peaks"), new byte[50], Token);
            await File.WriteAllTextAsync(
                storage.LibraryPath(id, track.LengthMs, ".json"), """{"status":1,"lufs":-12.5}""", Token);
        });
        var peaks = await admin.GetAsync($"/api/music/tracks/{id}/peaks");
        Assert.Equal((HttpStatusCode.OK, 50),
            (peaks.StatusCode, (await peaks.Content.ReadAsByteArrayAsync(Token)).Length));
        var preview = await admin.GetAsync($"/api/music/tracks/{id}/preview");
        Assert.Equal("audio/mpeg", preview.Content.Headers.ContentType?.MediaType);
        Assert.Equal("nosniff", preview.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("bytes", preview.Headers.AcceptRanges.Single());
        Assert.Equal(-1.5,
            (await admin.JsonAsync($"/api/music/tracks/{id}/cues")).GetProperty("gainDb").GetDouble());
    }

    [Fact]
    public async Task Quota_slots_are_validated_journaled_and_reported()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        var slot = new { name = "Jour", days = 127, start = "06:30", end = "22:30", threshold = 40 };
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PostAsync("/api/music/quota/slots", slot with { threshold = 101 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PostAsync("/api/music/quota/slots", slot with { days = 0 })).StatusCode);
        var created = await (await admin.PostAsync("/api/music/quota/slots", slot))
            .Content.ReadFromJsonAsync<JsonElement>(Token);
        var id = created.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent,
            (await admin.PutAsync($"/api/music/quota/slots/{id}", slot with { threshold = 35 })).StatusCode);

        var report = await admin.JsonAsync("/api/music/quota?from=2026-06-01&to=2026-06-07");
        var rows = report.GetProperty("data").GetProperty("rows");
        Assert.Equal(2, rows.GetArrayLength());
        Assert.Equal(35, rows[1].GetProperty("threshold").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.GetAsync("/api/music/quota?from=2026-06-07&to=2026-06-01")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent,
            (await admin.DeleteAsync($"/api/music/quota/slots/{id}")).StatusCode);
        await host.WithDbAsync(async db => Assert.Equal(3,
            await db.AuditEntries.CountAsync(e => e.ObjectType == "quota_slot", Token)));
    }

    [Fact]
    public async Task A_role_limited_to_a_show_reads_but_never_writes()
    {
        await using var host = await PortalHost.StartAsync();
        var show = await host.AddShowAsync("Matinale");
        await host.AddUserAsync("a@example.test", otp: false,
            new Grant(Role.Host, show), new Grant(Role.MusicProgrammer, show));
        var client = await host.SignInAsync("a@example.test");

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/music/tracks")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsync("/api/music/categories", new { name = "Gold" })).StatusCode);
    }

    [Fact]
    public async Task The_list_filters_counts_and_shows_the_history()
    {
        await using var host = await PortalHost.StartAsync(
            configure: services => services.AddSingleton<IAzuraCastClient>(new FakeLibrary()));
        var (admin, _) = await host.AdminAsync();
        Assert.Equal(HttpStatusCode.Accepted, (await admin.PostAsync("/api/music/sync")).StatusCode);
        await host.RunJobsAsync();

        var list = await admin.JsonAsync("/api/music/tracks?q=ete");
        var track = Assert.Single(list.GetProperty("items").EnumerateArray());
        Assert.Equal("L’été", track.GetProperty("title").GetString());
        Assert.False(track.GetProperty("isDuplicate").GetBoolean());
        var counts = list.GetProperty("counts");
        Assert.Equal((3, 3, 2), (counts.GetProperty("active").GetInt32(),
            counts.GetProperty("unknownLanguage").GetInt32(), counts.GetProperty("duplicates").GetInt32()));
        Assert.Equal(2, (await admin.JsonAsync("/api/music/tracks?status=duplicates"))
            .GetProperty("total").GetInt32());

        // Heure de la station (été à Paris), pas celle du serveur.
        Assert.EndsWith("+02:00", list.GetProperty("sync").GetProperty("lastSuccessAt").GetString());

        var id = track.GetProperty("id").GetGuid();
        await host.WithDbAsync(async db =>
        {
            db.Plays.Add(new Play
            {
                StationId = await db.Stations.Select(s => s.Id).SingleAsync(Token),
                EventId = "h24:1",
                Origin = PlayOrigin.H24,
                StartedAt = host.Time.Now,
                EndedAt = host.Time.Now.AddMinutes(3),
                MediaRef = "c",
            });
            await db.SaveChangesAsync(Token);
        });
        Assert.Equal(1, (await admin.JsonAsync($"/api/music/tracks/{id}")).GetProperty("plays").GetInt32());

        var category = await (await admin.PostAsync("/api/music/categories", new { name = "Gold" }))
            .Content.ReadFromJsonAsync<JsonElement>(Token);
        var categoryId = category.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict,
            (await admin.PostAsync("/api/music/categories", new { name = "gold" })).StatusCode);
        var bulk = await admin.PostAsync(
            "/api/music/tracks/bulk", new { ids = new[] { id }, changes = new { categoryId, language = "fra" } });
        Assert.Equal(HttpStatusCode.OK, bulk.StatusCode);
        Assert.Equal(1, (await admin.JsonAsync($"/api/music/tracks?category={categoryId}&language=fr"))
            .GetProperty("total").GetInt32());

        Assert.Equal(HttpStatusCode.NoContent,
            (await admin.DeleteAsync($"/api/music/categories/{categoryId}")).StatusCode);
        await host.WithDbAsync(async db =>
            Assert.All(await db.Tracks.ToListAsync(Token), t => Assert.Null(t.CategoryId)));
    }

    /// <summary>Trois titres, dont deux doublons.</summary>
    private sealed class FakeLibrary : IAzuraCastClient
    {
        public Task<bool> HasAdminAccessAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<AzuraCastMedia>> GetFilesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AzuraCastMedia>>(
            [
                new(1, "a", "m/1.mp3", 200, "Je veux", "Zaz"),
                new(2, "b", "m/2.mp3", 201, "je veux", "ZAZ"),
                new(3, "c", "m/3.mp3", 180, "L’été", "Joe Dassin"),
            ]);

        public Task<IReadOnlyList<AzuraCastPlaylist>> GetPlaylistsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AzuraCastPlaylist>>([]);

        public Task<AzuraCastPlaylist> CreatePlaylistAsync(
            string name, int weight, CancellationToken cancellationToken) => throw Down();

        public Task UpdatePlaylistAsync(
            int id, IReadOnlyDictionary<string, object> changes, CancellationToken cancellationToken) =>
            throw Down();

        public Task SetFilePlaylistsAsync(
            int id, IReadOnlyList<int> playlists, CancellationToken cancellationToken) => throw Down();

        public Task<NowPlaying> GetNowPlayingAsync(CancellationToken cancellationToken) =>
            throw Down();

        public Task<AzuraCastMedia> GetFileAsync(int id, CancellationToken cancellationToken) => throw Down();

        public Task SetTagsAsync(int id, string title, string artist, CancellationToken cancellationToken) =>
            throw Down();

        public Task UpdateTagsAsync(
            int id, IReadOnlyDictionary<string, string> tags, CancellationToken cancellationToken) =>
            throw Down();

        public Task UpdateCuesAsync(
            int id, IReadOnlyDictionary<string, double?> cues, CancellationToken cancellationToken) => throw Down();

        public Task<bool> DownloadAsync(
            int id, Stream target, long maxBytes, CancellationToken cancellationToken) => throw Down();

        public Task<IReadOnlyList<AzuraCastEntry>> ListDirectoryAsync(
            string directory, CancellationToken cancellationToken) => throw Down();

        public Task CreateDirectoryAsync(string parent, string name, CancellationToken cancellationToken) =>
            throw Down();

        public Task<AzuraCastMedia> UploadAsync(
            string directory, string fileName, Stream content, CancellationToken cancellationToken) => throw Down();

        private static AzuraCastException Down() => new(AzuraCastErrors.Unreachable, "Hors service.");
    }
}
