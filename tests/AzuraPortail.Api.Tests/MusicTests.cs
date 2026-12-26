using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Music;
using AzuraPortail.Core.Plays;
using AzuraPortail.Infrastructure.Accounts;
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
        public Task<IReadOnlyList<AzuraCastMedia>> GetFilesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AzuraCastMedia>>(
            [
                new(1, "a", "m/1.mp3", 200, "Je veux", "Zaz"),
                new(2, "b", "m/2.mp3", 201, "je veux", "ZAZ"),
                new(3, "c", "m/3.mp3", 180, "L’été", "Joe Dassin"),
            ]);

        public Task<NowPlaying> GetNowPlayingAsync(CancellationToken cancellationToken) =>
            throw Down();

        public Task<AzuraCastMedia> GetFileAsync(int id, CancellationToken cancellationToken) => throw Down();

        public Task SetTagsAsync(int id, string title, string artist, CancellationToken cancellationToken) =>
            throw Down();

        public Task UpdateTagsAsync(
            int id, IReadOnlyDictionary<string, string> tags, CancellationToken cancellationToken) =>
            throw Down();

        public Task<IReadOnlyList<AzuraCastEntry>> ListDirectoryAsync(
            string directory, CancellationToken cancellationToken) => throw Down();

        public Task CreateDirectoryAsync(string parent, string name, CancellationToken cancellationToken) =>
            throw Down();

        public Task<AzuraCastMedia> UploadAsync(
            string directory, string fileName, Stream content, CancellationToken cancellationToken) => throw Down();

        private static AzuraCastException Down() => new(AzuraCastErrors.Unreachable, "Hors service.");
    }
}
