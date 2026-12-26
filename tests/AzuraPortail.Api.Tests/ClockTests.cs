using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Music;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Music;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AzuraPortail.Api.Tests;

/// <summary>MUS-03 et MUS-04 : droits, contrôles et journal d'audit.</summary>
public sealed class ClockTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(Role.Host, true, false)]
    [InlineData(Role.StationManager, true, false)]
    [InlineData(Role.MusicProgrammer, true, true)]
    [InlineData(Role.Contributor, false, false)]
    [InlineData(Role.Editor, false, false)]
    [InlineData(Role.Sales, false, false)]
    public async Task Rights_follow_the_matrix(Role role, bool reads, bool writes)
    {
        await using var host = await PortalHost.StartAsync();
        await host.AdminAsync();
        await host.AddUserAsync("u@example.test", AccessMatrix.RequiresOtp(role), new Grant(role, null));
        var client = await host.SignInAsync("u@example.test");
        var id = Guid.CreateVersion7();

        foreach (var path in new[]
        {
            "/api/music/clocks", $"/api/music/clocks/{id}/preview", "/api/music/plan",
            $"/api/music/tracks/{id}/forbidden",
        })
        {
            Assert.Equal(reads, (await client.GetAsync(path)).StatusCode != HttpStatusCode.Forbidden);
        }

        var clock = new { name = "Jour", slots = new[] { id } };
        foreach (var response in new[]
        {
            await client.PostAsync("/api/music/clocks", clock),
            await client.PutAsync($"/api/music/clocks/{id}", clock),
            await client.DeleteAsync($"/api/music/clocks/{id}"),
            await client.PutAsync("/api/music/rotation-rules",
                new { titleMinutes = 1, artistMinutes = 1, albumMinutes = 1 }),
            await client.PutAsync($"/api/music/categories/{id}/rest", new { minutes = 60 }),
            await client.PutAsync($"/api/music/tracks/{id}/forbidden", Array.Empty<object>()),
            await client.PostAsync($"/api/music/plan/hours/{id}/regenerate"),
            await client.PutAsync($"/api/music/plan/picks/{id}", new { trackId = id }),
            await client.DeleteAsync($"/api/music/plan/picks/{id}"),
        })
        {
            Assert.Equal(writes, response.StatusCode != HttpStatusCode.Forbidden);
        }
    }

    [Fact]
    public async Task Clocks_are_validated_journaled_and_planned_from_the_grid()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        var category = await IdAsync(await admin.PostAsync("/api/music/categories", new { name = "Gold" }));

        foreach (var bad in new object[]
        {
            new { name = " ", slots = new[] { category } },
            new { name = "Jour", slots = Array.Empty<Guid>() },
            new { name = "Jour", slots = new[] { Guid.CreateVersion7() } },
            new { name = "Jour", slots = Enumerable.Repeat(category, MusicClock.MaxSlots + 1).ToArray() },
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync("/api/music/clocks", bad)).StatusCode);
        }

        var clock = new { name = "Jour", slots = new[] { category, category } };
        var id = await IdAsync(await admin.PostAsync("/api/music/clocks", clock));
        Assert.Equal(HttpStatusCode.Conflict,
            (await admin.PostAsync("/api/music/clocks", clock with { name = "JOUR" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsync(
            $"/api/music/clocks/{id}", new { name = "Jour", slots = new[] { category } })).StatusCode);

        // Une heure type ne va que sur un créneau « musique », et seulement si elle existe.
        Assert.Equal(HttpStatusCode.BadRequest, (await DraftAsync(admin, "live", id)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await DraftAsync(admin, "music", Guid.CreateVersion7())).StatusCode);
        var draft = await DraftAsync(admin, "music", id);
        Assert.Equal(HttpStatusCode.OK, draft.StatusCode);
        Assert.Equal(id, (await draft.Content.ReadFromJsonAsync<JsonElement>(Token))
            .GetProperty("slots")[0].GetProperty("clockId").GetGuid());
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"/api/music/clocks/{id}")).StatusCode);

        await host.WithDbAsync(async db =>
        {
            Assert.Equal(2, await db.AuditEntries.CountAsync(e => e.ObjectType == "clock", Token));
            Assert.True(await db.Jobs.AnyAsync(j => j.Type == ClockPlanner.Type, Token));
        });
    }

    [Fact]
    public async Task A_deleted_category_leaves_a_slot_to_fill()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        var category = await IdAsync(await admin.PostAsync("/api/music/categories", new { name = "Gold" }));
        await admin.PostAsync("/api/music/clocks", new { name = "Jour", slots = new[] { category } });

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/music/categories/{category}")).StatusCode);

        var view = await (await admin.GetAsync("/api/music/clocks")).Content.ReadFromJsonAsync<JsonElement>(Token);
        Assert.Equal(JsonValueKind.Null, view.GetProperty("clocks")[0].GetProperty("slots")[0].ValueKind);
        Assert.Equal(240, view.GetProperty("rules").GetProperty("titleMinutes").GetInt32());
    }

    [Theory]
    [InlineData(4320, 1440, 1440, HttpStatusCode.NoContent)]
    [InlineData(0, 0, 0, HttpStatusCode.NoContent)]
    [InlineData(4321, 60, 60, HttpStatusCode.BadRequest)]
    [InlineData(240, 1441, 60, HttpStatusCode.BadRequest)]
    [InlineData(240, 60, -1, HttpStatusCode.BadRequest)]
    public async Task Rules_have_bounds(int title, int artist, int album, HttpStatusCode expected)
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();

        Assert.Equal(expected, (await admin.PutAsync("/api/music/rotation-rules",
            new { titleMinutes = title, artistMinutes = artist, albumMinutes = album })).StatusCode);
    }

    private static async Task<HttpResponseMessage> DraftAsync(PortalClient client, string kind, Guid clock)
    {
        var draft = await (await client.GetAsync("/api/schedule/draft")).Content
            .ReadFromJsonAsync<JsonElement>(Token);
        return await client.PutAsync("/api/schedule/draft", new
        {
            versionId = draft.GetProperty("versionId"),
            revision = draft.GetProperty("revision"),
            slots = new[]
            {
                new { key = Guid.CreateVersion7(), day = "monday", time = "08:00", durationMinutes = 60, kind, clockId = clock },
            },
            exceptions = Array.Empty<object>(),
        });
    }

    private static async Task<Guid> IdAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("id").GetGuid();
}
