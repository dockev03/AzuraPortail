using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Audit;
using AzuraPortail.Infrastructure.Ads;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AzuraPortail.Api.Tests;

/// <summary>Clôture, ajustements, export et API de facturation (PUB-10).</summary>
public sealed partial class AdProofTests
{
    [Fact]
    public async Task Two_readings_of_a_closed_campaign_give_the_same_content_and_identifier()
    {
        await using var host = await PortalHost.StartAsync();
        var (manager, creator, campaign) = await SeedAsync(host);
        await AirAsync(host, campaign, 0);
        await SampleAsync(host, 10, 12, isLive: false);
        await AirAsync(host, campaign, 600, status: AdPlacementStatus.Missed);
        (manager, creator) = await EndPeriodAsync(host);
        var url = $"/api/campaigns/{campaign.Id}/closure";

        Assert.True((await manager.JsonAsync($"/api/campaigns/{campaign.Id}/proof"))
            .GetProperty("canClose").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PostAsync(url, new { })).StatusCode);
        var first = await creator.GetAsync(url + "/json");
        var firstText = await first.Content.ReadAsStringAsync(Token);

        // Ce qui change ensuite ne change pas le bilan.
        await host.WithDbAsync(async db =>
        {
            (await db.Advertisers.SingleAsync(Token)).Name = "Fournil du port";
            (await db.Stations.SingleAsync(Token)).Name = "Autre";
            await db.Plays.ExecuteDeleteAsync(Token);
            await db.SaveChangesAsync(Token);
        });
        var second = await (await creator.GetAsync(url + "/json")).Content.ReadAsStringAsync(Token);

        Assert.Equal(firstText, second);
        using var document = JsonDocument.Parse(firstText);
        var closureId = document.RootElement.GetProperty("closureId").GetGuid();
        var content = document.RootElement.GetProperty("closure");
        Assert.Equal("Fournil", content.GetProperty("advertiser").GetProperty("name").GetString());
        var airing = Assert.Single(content.GetProperty("airings").EnumerateArray());
        Assert.Equal("2026-06-10T07:00:00+02:00", airing.GetProperty("at").GetString());
        Assert.Equal("h24", airing.GetProperty("mode").GetString());
        Assert.Equal(11, airing.GetProperty("listeners").GetInt32());
        Assert.Single(content.GetProperty("missedIds").EnumerateArray());
        Assert.Contains("attachment", first.Content.Headers.ContentDisposition!.DispositionType, StringComparison.Ordinal);

        var proof = await manager.JsonAsync($"/api/campaigns/{campaign.Id}/proof");
        Assert.Equal(closureId, proof.GetProperty("closure").GetProperty("id").GetGuid());
        Assert.False(proof.GetProperty("canClose").GetBoolean());
        Assert.Equal(11, proof.GetProperty("airings")[0].GetProperty("listeners").GetInt32());
        var pdf = Encoding.Latin1.GetString(await (await manager.GetAsync($"/api/campaigns/{campaign.Id}/proof/pdf"))
            .Content.ReadAsByteArrayAsync(Token));
        Assert.Contains(closureId.ToString(), pdf, StringComparison.Ordinal);
        Assert.DoesNotContain("Document provisoire", pdf, StringComparison.Ordinal);

        var csv = Encoding.UTF8.GetString(await (await manager.GetAsync("/api/closures/csv"))
            .Content.ReadAsByteArrayAsync(Token)).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, csv.Length);
        Assert.Contains(closureId.ToString(), csv[1], StringComparison.Ordinal);
        Assert.EndsWith("\"H24\";\"11\";\"Retenu\";\"\"", csv[1], StringComparison.Ordinal);
        Assert.Single((await manager.JsonAsync("/api/closures/json")).EnumerateArray());
    }

    [Fact]
    public async Task A_campaign_closes_only_once_over_and_judged_and_then_stays_as_it_is()
    {
        await using var host = await PortalHost.StartAsync();
        var (manager, creator, campaign) = await SeedAsync(host);
        await AirAsync(host, campaign, 0, listeners: 3);
        await AirAsync(host, campaign, 600, status: AdPlacementStatus.Planned);
        var url = $"/api/campaigns/{campaign.Id}/closure";

        // En cours, puis terminée avec un passage à juger.
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PostAsync(url, new { })).StatusCode);
        (manager, creator) = await EndPeriodAsync(host);
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PostAsync(url, new { })).StatusCode);
        await host.WithDbAsync(db => db.AdPlacements.Where(p => p.Status == AdPlacementStatus.Planned)
            .ExecuteUpdateAsync(u => u.SetProperty(p => p.Status, AdPlacementStatus.Missed), Token));
        Assert.Equal(HttpStatusCode.Forbidden, (await creator.PostAsync(url, new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(url + "/json")).StatusCode);

        var both = await Task.WhenAll(manager.PostAsync(url, new { }), manager.PostAsync(url, new { }));
        Assert.Equal(
            [HttpStatusCode.NoContent, HttpStatusCode.Conflict],
            both.Select(r => r.StatusCode).Order());

        var sheet = await creator.JsonAsync($"/api/campaigns/{campaign.Id}");
        Assert.Equal(CampaignStatus.Closed, sheet.GetProperty("summary").GetProperty("phase").GetString());
        Assert.False(sheet.GetProperty("canEdit").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict,
            (await creator.DeleteAsync($"/api/campaigns/{campaign.Id}/spots/{campaign.Spot}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await creator.PostAsync($"/api/campaigns/{campaign.Id}/cancel", new { })).StatusCode);
        // Un autre secteur ne la remet pas en brouillon.
        var advertiser = sheet.GetProperty("summary").GetProperty("advertiserId").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await creator.PutAsync(
            $"/api/advertisers/{advertiser}", new { Name = "Fournil", Sector = "health" })).StatusCode);
        await host.WithDbAsync(async db =>
        {
            Assert.Equal(CampaignStatus.Closed, (await db.Campaigns.SingleAsync(Token)).Status);
            Assert.Single(await db.CampaignClosures.ToListAsync(Token));
            Assert.Equal(1, await db.AuditEntries.CountAsync(a => a.Action == AuditActions.CampaignClosed, Token));
            // La base elle-même refuse de réécrire un bilan.
            await Assert.ThrowsAnyAsync<Exception>(() => db.CampaignClosures.ExecuteUpdateAsync(
                u => u.SetProperty(c => c.Content, "{}"), Token));
        });
    }

    [Fact]
    public async Task A_late_proof_and_a_withdrawal_adjust_without_touching_the_frozen_content()
    {
        await using var host = await PortalHost.StartAsync();
        var (manager, creator, campaign) = await SeedAsync(host);
        var first = await AirAsync(host, campaign, 0, listeners: 12);
        var late = await AirAsync(host, campaign, 600, status: AdPlacementStatus.Missed);
        (manager, creator) = await EndPeriodAsync(host);
        var url = $"/api/campaigns/{campaign.Id}/closure";
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PostAsync(url, new { })).StatusCode);
        var frozen = (await manager.JsonAsync(url + "/json")).GetProperty("closure").GetRawText();

        // La preuve remonte après la clôture, puis le même jugement repasse : un seul ajustement.
        await ProveLateAsync(host, late, 600);
        await SettleAsync(host);
        await host.WithDbAsync(db => db.AdBreaks.ExecuteUpdateAsync(
            u => u.SetProperty(b => b.SettledAt, (DateTimeOffset?)null), Token));
        await SettleAsync(host);

        var after = await manager.JsonAsync(url + "/json");
        Assert.Equal(frozen, after.GetProperty("closure").GetRawText());
        var added = Assert.Single(after.GetProperty("adjustments").EnumerateArray());
        Assert.Equal("late_proof", added.GetProperty("kind").GetString());
        Assert.Equal(late, added.GetProperty("airing").GetProperty("id").GetGuid());
        Assert.Equal(2, after.GetProperty("airedAfterAdjustments").GetInt32());

        var withdrawal = new { AiringId = first, Reason = "Son coupé à l'antenne" };
        Assert.Equal(HttpStatusCode.Forbidden,
            (await creator.PostAsync(url + "/adjustments", withdrawal)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await manager.PostAsync(url + "/adjustments", new { AiringId = first, Reason = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await manager.PostAsync(url + "/adjustments", withdrawal)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await manager.PostAsync(url + "/adjustments", withdrawal)).StatusCode);

        var end = await manager.JsonAsync(url + "/json");
        Assert.Equal(frozen, end.GetProperty("closure").GetRawText());
        Assert.Equal([1, 2], end.GetProperty("adjustments").EnumerateArray()
            .Select(a => a.GetProperty("number").GetInt32()));
        Assert.Equal(1, end.GetProperty("airedAfterAdjustments").GetInt32());
        var proof = await manager.JsonAsync($"/api/campaigns/{campaign.Id}/proof");
        Assert.Equal(late, Assert.Single(proof.GetProperty("airings").EnumerateArray()).GetProperty("id").GetGuid());
        var csv = Encoding.UTF8.GetString(await (await manager.GetAsync(url + "/csv"))
            .Content.ReadAsByteArrayAsync(Token)).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.EndsWith("\"Retiré après clôture\";\"Son coupé à l'antenne\"", csv[1], StringComparison.Ordinal);
        Assert.EndsWith("\"Ajouté après clôture\";\"\"", csv[2], StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_billing_key_reads_closed_campaigns_only_and_is_stored_hashed()
    {
        await using var host = await PortalHost.StartAsync();
        var (manager, _, campaign) = await SeedAsync(host);
        await AirAsync(host, campaign, 0, listeners: 12);
        await host.AddUserAsync("admin@example.test", otp: true, new Grant(Role.Admin, null));
        var admin = await host.SignInAsync("admin@example.test");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await manager.PostAsync("/api/api-keys", new { Name = "Compta" })).StatusCode);
        var created = await admin.PostAsync("/api/api-keys", new { Name = "Compta" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var body = JsonDocument.Parse(await created.Content.ReadAsStringAsync(Token));
        var key = body.RootElement.GetProperty("key").GetString()!;
        var id = body.RootElement.GetProperty("id").GetGuid();
        using var billing = host.Server.CreateClient();

        Task<HttpResponseMessage> ReadAsync(string url, string? token)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            return billing.SendAsync(request, Token);
        }

        async Task<JsonElement> ListAsync()
        {
            var response = await ReadAsync("/api/billing/v1/closures", key);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var list = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token));
            return list.RootElement.Clone();
        }

        // Ouverte : invisible.
        Assert.Empty((await ListAsync()).EnumerateArray());
        (manager, _) = await EndPeriodAsync(host);
        Assert.Equal(HttpStatusCode.NoContent,
            (await manager.PostAsync($"/api/campaigns/{campaign.Id}/closure", new { })).StatusCode);

        var closureId = Assert.Single((await ListAsync()).EnumerateArray()).GetProperty("closureId").GetGuid();
        var one = $"/api/billing/v1/closures/{closureId}";
        var firstRead = await (await ReadAsync(one, key)).Content.ReadAsStringAsync(Token);
        Assert.Equal(firstRead, await (await ReadAsync(one, key)).Content.ReadAsStringAsync(Token));
        Assert.Equal(HttpStatusCode.NotFound, (await ReadAsync($"/api/billing/v1/closures/{campaign.Id}", key)).StatusCode);
        // La clé n'ouvre rien d'autre, et une session n'ouvre pas la facturation.
        Assert.Equal(HttpStatusCode.Unauthorized, (await ReadAsync("/api/campaigns", key)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await ReadAsync("/api/studio/v1/plan", key)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await manager.GetAsync(one)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await ReadAsync(one, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await ReadAsync(one, key + "x")).StatusCode);

        await host.WithDbAsync(async db =>
        {
            var stored = await db.ApiKeys.AsNoTracking().SingleAsync(Token);
            Assert.Equal(32, stored.TokenHash!.Length);
            Assert.NotNull(stored.LastUsedAt);
            Assert.All(await db.AuditEntries.AsNoTracking().ToListAsync(Token), entry =>
                Assert.DoesNotContain(key, $"{entry.ObjectLabel}{entry.Before}{entry.After}", StringComparison.Ordinal));
        });
        var keys = await (await admin.GetAsync("/api/api-keys")).Content.ReadAsStringAsync(Token);
        Assert.DoesNotContain(key, keys, StringComparison.Ordinal);

        admin = await host.SignInAsync("admin@example.test");
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/api-keys/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await ReadAsync(one, key)).StatusCode);
    }

    /// <summary>La campagne est passée : les sessions aussi, il faut se reconnecter.</summary>
    private static async Task<(PortalClient Manager, PortalClient Creator)> EndPeriodAsync(PortalHost host)
    {
        host.Time.Now = new(2026, 7, 2, 8, 0, 0, TimeSpan.Zero);
        return (await host.SignInAsync("resp@example.test"), await host.SignInAsync("com@example.test"));
    }

    /// <summary>Le studio ou AzuraCast renvoie après coup la preuve d'un passage jugé manqué.</summary>
    private static Task ProveLateAsync(PortalHost host, Guid placement, double at) =>
        host.WithDbAsync(async db =>
        {
            var screen = await db.AdPlacements.Where(p => p.Id == placement).Select(p => p.AdBreakId)
                .SingleAsync(Token);
            var itemId = (await db.AdBreaks.SingleAsync(b => b.Id == screen, Token)).PlayoutItemId!.Value;
            var item = await db.PlayoutItems.Include(i => i.Media).SingleAsync(i => i.Id == itemId, Token);
            item.SettledAt = host.Time.Now;
            item.Media[0].PlayedMs = 30_000;
            db.Plays.Add(new()
            {
                StationId = item.StationId,
                EventId = $"late:{at}",
                Origin = Core.Plays.PlayOrigin.H24,
                StartedAt = _seven.AddSeconds(at),
                EndedAt = _seven.AddSeconds(at + 30),
                PlanItemId = item.Id,
                MediaPosition = 1,
                Listeners = 4,
            });
            await db.SaveChangesAsync(Token);
        });

    private static async Task SettleAsync(PortalHost host)
    {
        await host.WithDbAsync(async db =>
        {
            db.Jobs.Add(new()
            {
                Type = SettleAds.Type,
                Payload = "{}",
                RunAt = host.Time.Now,
                MaxAttempts = 1,
            });
            await db.SaveChangesAsync(Token);
        });
        await host.RunJobsAsync();
    }
}
