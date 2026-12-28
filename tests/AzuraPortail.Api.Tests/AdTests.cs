using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audit;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AzuraPortail.Api.Tests;

public sealed class AdTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Sales_enters_a_campaign_and_the_station_manager_approves_it()
    {
        await using var host = await PortalHost.StartAsync();
        var (sales, manager) = await TeamAsync(host);
        var advertiser = await AdvertiserAsync(sales);
        var id = await CampaignAsync(sales, advertiser);

        Assert.Equal(HttpStatusCode.Forbidden,
            (await sales.PostAsync($"/api/campaigns/{id}/approve", new { revision = 1 })).StatusCode);
        var stale = await manager.PostAsync($"/api/campaigns/{id}/approve", new { revision = 7 });
        Assert.Equal("campaign_changed", await PortalClient.CodeAsync(stale));
        Assert.Equal(HttpStatusCode.NoContent,
            (await manager.PostAsync($"/api/campaigns/{id}/approve", new { revision = 1 })).StatusCode);

        var view = await manager.JsonAsync($"/api/campaigns/{id}");
        // Le 10 juin 2026, à l'heure des essais, la période est commencée.
        Assert.Equal("running", view.GetProperty("summary").GetProperty("phase").GetString());
        Assert.False(view.GetProperty("canEdit").GetBoolean());
        var window = Assert.Single(view.GetProperty("windows").EnumerateArray());
        Assert.Equal("07:00:00", window.GetProperty("start").GetString());
        await host.WithDbAsync(async db => Assert.Equal(1,
            await db.AuditEntries.CountAsync(e => e.Action == AuditActions.CampaignApproved, Token)));
    }

    [Fact]
    public async Task A_change_to_what_was_approved_needs_a_new_approval()
    {
        await using var host = await PortalHost.StartAsync();
        var (sales, manager) = await TeamAsync(host);
        var advertiser = await AdvertiserAsync(sales);
        var id = await CampaignAsync(sales, advertiser);
        await manager.PostAsync($"/api/campaigns/{id}/approve", new { revision = 1 });

        await sales.PutAsync($"/api/campaigns/{id}", Campaign(advertiser, name: "Rentrée 2026"));
        Assert.Equal("approved", await StatusAsync(sales, id));

        await sales.PutAsync($"/api/campaigns/{id}", Campaign(advertiser, airings: 80));
        Assert.Equal("draft", await StatusAsync(sales, id));

        await manager.PostAsync($"/api/campaigns/{id}/approve", new { revision = 2 });
        await sales.PutAsync($"/api/advertisers/{advertiser}", new { name = "Cave du port", sector = "alcohol" });
        Assert.Equal("draft", await StatusAsync(sales, id));
    }

    [Fact]
    public async Task Pause_resume_cancel_and_delete_follow_the_status()
    {
        await using var host = await PortalHost.StartAsync();
        var (sales, manager) = await TeamAsync(host);
        var advertiser = await AdvertiserAsync(sales);
        var id = await CampaignAsync(sales, advertiser);

        var early = await sales.PostAsync($"/api/campaigns/{id}/pause");
        Assert.Equal("campaign_state", await PortalClient.CodeAsync(early));
        await manager.PostAsync($"/api/campaigns/{id}/approve", new { revision = 1 });
        Assert.Equal(HttpStatusCode.NoContent, (await sales.PostAsync($"/api/campaigns/{id}/pause")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await sales.PostAsync($"/api/campaigns/{id}/resume")).StatusCode);
        var kept = await sales.DeleteAsync($"/api/campaigns/{id}");
        Assert.Equal("campaign_state", await PortalClient.CodeAsync(kept));
        var used = await sales.DeleteAsync($"/api/advertisers/{advertiser}");
        Assert.Equal("advertiser_in_use", await PortalClient.CodeAsync(used));
        Assert.Equal(HttpStatusCode.NoContent, (await sales.PostAsync($"/api/campaigns/{id}/cancel")).StatusCode);
        var frozen = await sales.PutAsync($"/api/campaigns/{id}", Campaign(advertiser));
        Assert.Equal("campaign_state", await PortalClient.CodeAsync(frozen));

        var draft = await CampaignAsync(sales, advertiser);
        Assert.Equal(HttpStatusCode.NoContent, (await sales.DeleteAsync($"/api/campaigns/{draft}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await sales.GetAsync($"/api/campaigns/{draft}")).StatusCode);
    }

    [Fact]
    public async Task Ended_campaign_cannot_be_approved_and_wrong_entries_are_refused()
    {
        await using var host = await PortalHost.StartAsync();
        var (sales, manager) = await TeamAsync(host);
        var advertiser = await AdvertiserAsync(sales);
        var past = await CampaignAsync(sales, advertiser, start: "2026-05-01", end: "2026-06-09");

        var refused = await manager.PostAsync($"/api/campaigns/{past}/approve", new { revision = 1 });
        Assert.Equal("campaign_ended", await PortalClient.CodeAsync(refused));
        Assert.Equal(HttpStatusCode.BadRequest,
            (await sales.PostAsync("/api/advertisers", new { name = "X", sector = "tabac" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await sales.PostAsync("/api/campaigns", Campaign(advertiser, airings: 0))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await sales.PostAsync("/api/campaigns", Campaign(advertiser, start: "2026-09-02", end: "2026-09-01")))
                .StatusCode);
    }

    [Fact]
    public async Task Campaign_rights_follow_the_matrix()
    {
        await using var host = await PortalHost.StartAsync();
        var (sales, manager) = await TeamAsync(host);
        var advertiser = await AdvertiserAsync(sales);
        var id = await CampaignAsync(sales, advertiser);
        var show = await host.AddShowAsync("Matinale");
        await host.AddUserAsync("animateur@example.test", otp: false, new Grant(Role.Host, show));
        var animator = await host.SignInAsync("animateur@example.test");

        foreach (var path in new[] { "/api/advertisers", "/api/campaigns", $"/api/campaigns/{id}" })
        {
            Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync(path)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await animator.GetAsync(path)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client().GetAsync(path)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Forbidden,
            (await manager.PostAsync("/api/campaigns", Campaign(advertiser))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsync($"/api/campaigns/{id}/cancel")).StatusCode);
        var upload = await manager.PostAsync("/api/uploads",
            new { campaignId = id, fileName = "a.wav", size = 10, fingerprint = Hash([1]) });
        Assert.Equal(HttpStatusCode.Forbidden, upload.StatusCode);
    }

    [Fact]
    public async Task Spot_is_checked_then_approved_on_the_version_heard()
    {
        await using var host = await PortalHost.StartAsync();
        var (sales, manager) = await TeamAsync(host);
        var advertiser = await AdvertiserAsync(sales);
        var id = await CampaignAsync(sales, advertiser);

        await DepositSpotAsync(sales, id, await ToneAsync());
        var waiting = await SpotAsync(sales, id);
        var spot = waiting.GetProperty("id").GetGuid();
        var early = await manager.PostAsync($"/api/campaigns/{id}/spots/{spot}/approve", new { versionId = spot });
        Assert.Equal("spot_sound_not_ready", await PortalClient.CodeAsync(early));
        await host.RunJobsAsync();

        var ready = await SpotAsync(sales, id);
        Assert.Equal("ready", ready.GetProperty("soundStatus").GetString());
        Assert.Equal("pending", ready.GetProperty("status").GetString());
        var version = ready.GetProperty("versionId").GetGuid();
        var preview = await manager.GetAsync($"/api/campaigns/{id}/spots/{spot}/preview?version={version}");
        Assert.Equal("audio/mpeg", preview.Content.Headers.ContentType?.MediaType);
        // Un spot n'est pas un son d'émission : il n'apparaît pas parmi les sons.
        var (admin, _) = await host.AdminAsync();
        Assert.Empty((await admin.JsonAsync("/api/sounds")).EnumerateArray());

        Assert.Equal(HttpStatusCode.NoContent,
            (await manager.PostAsync($"/api/campaigns/{id}/spots/{spot}/approve", new { versionId = version }))
                .StatusCode);
        Assert.Equal("approved", (await SpotAsync(sales, id)).GetProperty("status").GetString());

        // Une autre version retenue : à valider de nouveau.
        var other = ready.GetProperty("versions").EnumerateArray()
            .Select(v => v.GetProperty("id").GetGuid()).FirstOrDefault(v => v != version);
        if (other != Guid.Empty)
        {
            await sales.PutAsync($"/api/campaigns/{id}/spots/{spot}/version", new { versionId = other });
            Assert.Equal("pending", (await SpotAsync(sales, id)).GetProperty("status").GetString());
        }

        var empty = await manager.PostAsync($"/api/campaigns/{id}/spots/{spot}/reject", new { reason = " " });
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        await manager.PostAsync($"/api/campaigns/{id}/spots/{spot}/reject", new { reason = "Prix périmé" });
        Assert.Equal("Prix périmé", (await SpotAsync(sales, id)).GetProperty("rejectionReason").GetString());
        Assert.Equal(HttpStatusCode.NoContent,
            (await sales.PutAsync($"/api/campaigns/{id}/spots/{spot}",
                new { weight = 3, validFrom = "2026-06-01", validUntil = "2026-06-30" })).StatusCode);
        Assert.Equal(3, (await SpotAsync(sales, id)).GetProperty("weight").GetInt32());
        Assert.Equal(HttpStatusCode.NoContent,
            (await sales.DeleteAsync($"/api/campaigns/{id}/spots/{spot}")).StatusCode);
        Assert.Empty((await sales.JsonAsync($"/api/campaigns/{id}")).GetProperty("spots").EnumerateArray());
    }

    [Fact]
    public async Task Nobody_approves_their_own_entry_except_an_admin()
    {
        await using var host = await PortalHost.StartAsync();
        await host.AddUserAsync(
            "double@example.test", otp: true, new Grant(Role.Sales, null), new Grant(Role.StationManager, null));
        var both = await host.SignInAsync("double@example.test");
        var (admin, _) = await host.AdminAsync();
        var id = await CampaignAsync(both, await AdvertiserAsync(both));

        var own = await both.PostAsync($"/api/campaigns/{id}/approve", new { revision = 1 });
        Assert.Equal("ad_self_approval", await PortalClient.CodeAsync(own));
        var adminId = await CampaignAsync(admin, await AdvertiserAsync(admin));
        Assert.Equal(HttpStatusCode.NoContent,
            (await admin.PostAsync($"/api/campaigns/{adminId}/approve", new { revision = 1 })).StatusCode);
    }

    internal static async Task<(PortalClient Sales, PortalClient Manager)> TeamAsync(PortalHost host)
    {
        await host.AddUserAsync("commercial@example.test", otp: false, new Grant(Role.Sales, null));
        await host.AddUserAsync("antenne@example.test", otp: true, new Grant(Role.StationManager, null));
        return (await host.SignInAsync("commercial@example.test"), await host.SignInAsync("antenne@example.test"));
    }

    internal static async Task<Guid> AdvertiserAsync(PortalClient client) =>
        await IdAsync(await client.PostAsync("/api/advertisers", new { name = "Boulangerie", sector = "other" }));

    internal static async Task<Guid> CampaignAsync(
        PortalClient client, Guid advertiser, string start = "2026-06-01", string end = "2026-06-30") =>
        await IdAsync(await client.PostAsync("/api/campaigns", Campaign(advertiser, start: start, end: end)));

    private static object Campaign(
        Guid advertiser, string name = "Été", int airings = 60, string start = "2026-06-01",
        string end = "2026-06-30") => new
        {
            advertiserId = advertiser,
            name,
            startDate = start,
            endDate = end,
            plannedAirings = airings,
            windows = new[] { new { days = new[] { "monday", "friday" }, start = "07:00", end = "09:00" } },
        };

    internal static async Task<Guid> IdAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("id").GetGuid();
    }

    internal static async Task<string?> StatusAsync(PortalClient client, Guid id) =>
        (await client.JsonAsync($"/api/campaigns/{id}")).GetProperty("summary").GetProperty("status").GetString();

    internal static async Task<JsonElement> SpotAsync(PortalClient client, Guid campaign) =>
        Assert.Single((await client.JsonAsync($"/api/campaigns/{campaign}")).GetProperty("spots").EnumerateArray());

    internal static async Task DepositSpotAsync(PortalClient client, Guid campaign, byte[] file)
    {
        var started = await client.PostAsync("/api/uploads",
            new { campaignId = campaign, fileName = "spot.wav", size = file.Length, fingerprint = Hash(file) });
        Assert.Equal(HttpStatusCode.OK, started.StatusCode);
        var upload = (await started.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("id").GetGuid();
        var sent = await client.PutBytesAsync($"/api/uploads/{upload}?offset=0", file, Hash(file));
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        Assert.Equal(HttpStatusCode.Created,
            (await client.PostAsync($"/api/uploads/{upload}/complete")).StatusCode);
    }

    internal static string Hash(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    internal static async Task<byte[]> ToneAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), $"spot-{Guid.NewGuid():N}.wav");
        using var process = Process.Start("ffmpeg",
            ["-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "sine=frequency=440:duration=2", path]);
        await process.WaitForExitAsync(Token);
        var bytes = await File.ReadAllBytesAsync(path, Token);
        File.Delete(path);
        return bytes;
    }
}
