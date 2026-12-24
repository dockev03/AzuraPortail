using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audit;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static AzuraPortail.Api.Tests.AdTests;

namespace AzuraPortail.Api.Tests;

public sealed class AdBreakTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_screen_needs_two_ready_jingles_and_no_overlap()
    {
        await using var host = await PortalHost.StartAsync();
        var (sales, manager) = await TeamAsync(host);
        var jingle = await JingleAsync(manager);

        var early = await manager.PostAsync("/api/ad-breaks", Screen(jingle, "08:00"));
        Assert.Equal("ad_break_jingle", await PortalClient.CodeAsync(early));
        await host.RunJobsAsync();
        var missing = await manager.PostAsync("/api/ad-breaks", Screen(Guid.NewGuid(), "08:00"));
        Assert.Equal("ad_break_jingle", await PortalClient.CodeAsync(missing));

        var id = await IdAsync(await manager.PostAsync("/api/ad-breaks", Screen(jingle, "08:00")));
        var overlap = await manager.PostAsync("/api/ad-breaks", Screen(jingle, "08:01"));
        Assert.Equal("ad_break_overlap", await PortalClient.CodeAsync(overlap));
        Assert.Equal(HttpStatusCode.NoContent,
            (await manager.PutAsync($"/api/ad-breaks/{id}", Screen(jingle, "08:30"))).StatusCode);

        var used = await manager.DeleteAsync($"/api/jingles/{jingle}");
        Assert.Equal("jingle_in_use", await PortalClient.CodeAsync(used));
        Assert.True(Assert.Single((await sales.JsonAsync("/api/jingles")).EnumerateArray())
            .GetProperty("inUse").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await manager.DeleteAsync($"/api/ad-breaks/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await manager.DeleteAsync($"/api/jingles/{jingle}")).StatusCode);
        await host.WithDbAsync(async db => Assert.Equal(1,
            await db.AuditEntries.CountAsync(e => e.Action == AuditActions.AdBreakDeleted, Token)));
    }

    [Fact]
    public async Task Screen_and_rule_rights_follow_the_matrix()
    {
        await using var host = await PortalHost.StartAsync();
        var (sales, manager) = await TeamAsync(host);
        var show = await host.AddShowAsync("Matinale");
        await host.AddUserAsync("animateur@example.test", otp: false, new Grant(Role.Host, show));
        var animator = await host.SignInAsync("animateur@example.test");

        foreach (var path in new[] { "/api/ad-breaks", "/api/jingles", "/api/ad-rules" })
        {
            Assert.Equal(HttpStatusCode.OK, (await sales.GetAsync(path)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await animator.GetAsync(path)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client().GetAsync(path)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Forbidden,
            (await sales.PostAsync("/api/ad-breaks", Screen(Guid.NewGuid(), "08:00"))).StatusCode);
        var upload = await sales.PostAsync("/api/uploads",
            new { jingle = true, fileName = "j.wav", size = 10, fingerprint = Hash([1]) });
        Assert.Equal(HttpStatusCode.Forbidden, upload.StatusCode);
        var rule = new { windows = Array.Empty<object>() };
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PutAsync("/api/ad-rules/alcohol", rule)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await manager.PostAsync("/api/ad-rules/alcohol/confirm")).StatusCode);
    }

    [Fact]
    public async Task The_alcohol_rule_is_applied_until_changed_and_must_be_confirmed_again()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();

        var shipped = await RuleAsync(admin, "alcohol");
        Assert.True(shipped.GetProperty("needsConfirmation").GetBoolean());
        Assert.Equal(2, shipped.GetProperty("windows").GetArrayLength());
        Assert.False((await RuleAsync(admin, "credit")).GetProperty("needsConfirmation").GetBoolean());

        Assert.Equal(HttpStatusCode.NoContent,
            (await admin.PostAsync("/api/ad-rules/alcohol/confirm")).StatusCode);
        var confirmed = await RuleAsync(admin, "alcohol");
        Assert.False(confirmed.GetProperty("needsConfirmation").GetBoolean());
        Assert.Equal(2, confirmed.GetProperty("windows").GetArrayLength());

        var stricter = new
        {
            windows = new[] { new { days = new[] { "sunday" }, start = "00:00", end = "00:00" } },
            mention = "À consommer avec modération.",
        };
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsync("/api/ad-rules/alcohol", stricter)).StatusCode);
        var changed = await RuleAsync(admin, "alcohol");
        Assert.True(changed.GetProperty("needsConfirmation").GetBoolean());
        Assert.Single(changed.GetProperty("windows").EnumerateArray());
        await host.WithDbAsync(async db =>
        {
            Assert.Equal(1, await db.AuditEntries.CountAsync(e => e.Action == AuditActions.AdRuleConfirmed, Token));
            Assert.Equal(1, await db.AuditEntries.CountAsync(e => e.Action == AuditActions.AdRuleUpdated, Token));
        });
    }

    [Fact]
    public async Task Capacity_is_announced_while_typing_and_on_the_campaign()
    {
        await using var host = await PortalHost.StartAsync();
        var (sales, manager) = await TeamAsync(host);
        var jingle = await JingleAsync(manager);
        await host.RunJobsAsync();
        // Tranche 7h à 9h, lundi et vendredi, du 1er au 30 juin ; on est le 10 juin à 14h à Paris.
        await IdAsync(await manager.PostAsync("/api/ad-breaks", Screen(jingle, "08:00")));
        var other = await AdvertiserAsync(sales, "other");

        Assert.Equal(6, await CapacityAsync(sales, other));
        // Secteur alcool : 8h est permis le lundi et le vendredi.
        var wine = await AdvertiserAsync(sales, "alcohol");
        Assert.Equal(6, await CapacityAsync(sales, wine));
        var id = await IdAsync(await sales.PostAsync("/api/campaigns", Campaign(wine)));
        var view = await sales.JsonAsync($"/api/campaigns/{id}");
        Assert.Equal(6, view.GetProperty("capacity").GetInt32());
        Assert.NotNull(view.GetProperty("mention").GetString());
    }

    [Fact]
    public async Task Approvers_are_told_about_a_campaign_then_a_spot_ready_to_hear()
    {
        await using var host = await PortalHost.StartAsync();
        var (sales, manager) = await TeamAsync(host);
        var id = await IdAsync(await sales.PostAsync(
            "/api/campaigns", Campaign(await AdvertiserAsync(sales, "alcohol"))));
        Assert.Equal(1, await CountAsync(host, "ad.campaign_submitted"));

        await DepositSpotAsync(sales, id, await ToneAsync());
        Assert.Equal(0, await CountAsync(host, "ad.spot_submitted"));
        await host.RunJobsAsync();
        Assert.Equal(1, await CountAsync(host, "ad.spot_submitted"));

        // Retouche d'un brouillon : rien. Retour d'une campagne validée en brouillon : prévenu.
        var advertiser = (await sales.JsonAsync($"/api/campaigns/{id}")).GetProperty("summary")
            .GetProperty("advertiserId").GetGuid();
        await sales.PutAsync($"/api/campaigns/{id}", Campaign(advertiser, airings: 70));
        Assert.Equal(1, await CountAsync(host, "ad.campaign_submitted"));
        await manager.PostAsync($"/api/campaigns/{id}/approve", new { revision = 2 });
        await sales.PutAsync($"/api/campaigns/{id}", Campaign(advertiser, airings: 80));
        Assert.Equal(2, await CountAsync(host, "ad.campaign_submitted"));

        // La mention est exigée par le serveur.
        var spot = await SpotAsync(sales, id);
        var path = $"/api/campaigns/{id}/spots/{spot.GetProperty("id").GetGuid()}/approve";
        var version = spot.GetProperty("versionId").GetGuid();
        var refused = await manager.PostAsync(path, new { versionId = version });
        Assert.Equal("spot_mention_required", await PortalClient.CodeAsync(refused));
        Assert.Equal(HttpStatusCode.NoContent,
            (await manager.PostAsync(path, new { versionId = version, mentionConfirmed = true })).StatusCode);

        // Mention changée par l'admin : le spot est à revérifier.
        var (admin, _) = await host.AdminAsync();
        await admin.PutAsync("/api/ad-rules/alcohol", new { windows = Array.Empty<object>(), mention = "Nouvelle." });
        Assert.Equal("pending", (await SpotAsync(sales, id)).GetProperty("status").GetString());

        // Validé de nouveau puis annonceur passé à un secteur à mention : remis en attente, et signalé.
        await manager.PostAsync(path, new { versionId = version, mentionConfirmed = true });
        await admin.PutAsync("/api/ad-rules/health", new { windows = Array.Empty<object>(), mention = "Santé." });
        var before = await CountAsync(host, "ad.spot_submitted");
        await sales.PutAsync($"/api/advertisers/{advertiser}", new { name = "Maison", sector = "health" });
        Assert.Equal("pending", (await SpotAsync(sales, id)).GetProperty("status").GetString());
        Assert.True(await CountAsync(host, "ad.spot_submitted") > before);
    }

    internal static object Screen(Guid jingle, string time) => new
    {
        name = "Matin",
        days = new[] { "monday", "tuesday", "wednesday", "thursday", "friday" },
        time,
        mode = "soft",
        toleranceMinutes = 5,
        maxSeconds = 120,
        openingJingleId = jingle,
        closingJingleId = jingle,
    };

    internal static object Campaign(Guid advertiser, int airings = 60) => new
    {
        advertiserId = advertiser,
        name = "Été",
        startDate = "2026-06-01",
        endDate = "2026-06-30",
        plannedAirings = airings,
        windows = new[] { new { days = new[] { "monday", "friday" }, start = "07:00", end = "09:00" } },
    };

    private static async Task<Guid> AdvertiserAsync(PortalClient client, string sector) =>
        await IdAsync(await client.PostAsync("/api/advertisers", new { name = $"Maison {sector}", sector }));

    private static async Task<int> CapacityAsync(PortalClient client, Guid advertiser)
    {
        var response = await client.PostAsync("/api/campaigns/capacity", Campaign(advertiser));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("available").GetInt32();
    }

    private static async Task<JsonElement> RuleAsync(PortalClient client, string sector) =>
        (await client.JsonAsync("/api/ad-rules")).EnumerateArray()
            .Single(r => r.GetProperty("sector").GetString() == sector);

    private static async Task<int> CountAsync(PortalHost host, string type)
    {
        var count = 0;
        await host.WithDbAsync(async db => count = await db.Notifications.CountAsync(n => n.Type == type, Token));
        return count;
    }

    internal static async Task<Guid> JingleAsync(PortalClient client)
    {
        var file = await ToneAsync();
        var started = await client.PostAsync("/api/uploads",
            new { jingle = true, fileName = "jingle.wav", size = file.Length, fingerprint = Hash(file) });
        Assert.Equal(HttpStatusCode.OK, started.StatusCode);
        var upload = (await started.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("id").GetGuid();
        await client.PutBytesAsync($"/api/uploads/{upload}?offset=0", file, Hash(file));
        return await IdAsync(await client.PostAsync($"/api/uploads/{upload}/complete"));
    }
}
