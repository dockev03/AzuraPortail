using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AzuraPortail.Api.Accounts;
using AzuraPortail.Api.Devices;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Devices;
using AzuraPortail.StudioSimulator;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AzuraPortail.Api.Tests.Devices;

public sealed class DeviceTests
{
    private const string PairPath = "/api/studio/v1/pair";

    private const string HelloPath = "/api/studio/v1/hello";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("antenna_live")]
    [InlineData("encoder")]
    public async Task Simulated_device_pairs_and_says_hello(string kind)
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        var (id, code) = await CreateAsync(admin, kind);
        var studio = Studio(host);

        // Le code est recopié à la main : casse et tiret ne comptent pas.
        var pairing = await studio.PairAsync(code.Replace("-", "").ToLowerInvariant(), "1.2.3", Token);
        var hello = await studio.HelloAsync(Token);

        Assert.Equal((id, "Studio 1", kind), (pairing.DeviceId, pairing.Name, pairing.Kind));
        Assert.Equal("Test", hello.StationName);
        Assert.Equal(host.Time.Now, hello.ServerTime);
        Assert.NotEmpty(hello.Version);
        var listed = Assert.Single((await admin.JsonAsync("/api/devices")).EnumerateArray());
        Assert.Equal("paired", listed.GetProperty("status").GetString());
        Assert.Equal("1.2.3", listed.GetProperty("version").GetString());
    }

    [Fact]
    public async Task Code_works_once_and_expires_after_ten_minutes()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        var (_, used) = await CreateAsync(admin);
        await Studio(host).PairAsync(used, "1", Token);
        var (_, late) = await CreateAsync(admin);
        host.Time.Now += TimeSpan.FromMinutes(10);
        var client = host.Client();

        foreach (var code in new[] { used, late, "AAAA-AAAA", "" })
        {
            var response = await client.PostAsync(PairPath, new { code });
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("pairing_invalid", await PortalClient.CodeAsync(response));
        }
    }

    [Fact]
    public async Task Simultaneous_pairings_give_a_single_token()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        var (_, code) = await CreateAsync(admin);

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 5).Select(_ => host.Client().PostAsync(PairPath, new { code })));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(4, responses.Count(r => r.StatusCode == HttpStatusCode.BadRequest));
    }

    [Fact]
    public async Task Revoked_device_is_refused_at_its_next_request()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        var (id, code) = await CreateAsync(admin);
        var studio = Studio(host);
        await studio.PairAsync(code, "1", Token);
        await studio.HelloAsync(Token);
        var (pendingId, pendingCode) = await CreateAsync(admin);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/devices/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/devices/{pendingId}")).StatusCode);

        var refused = await Assert.ThrowsAsync<StudioApiException>(() => studio.HelloAsync(Token));
        Assert.Equal((HttpStatusCode.Unauthorized, "unauthenticated"), (refused.Status, refused.Code));
        await Assert.ThrowsAsync<StudioApiException>(() => Studio(host).PairAsync(pendingCode, "1", Token));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync($"/api/devices/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task Studio_routes_ignore_the_session_cookie()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();

        var response = await admin.GetAsync(HelloPath);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("unauthenticated", await PortalClient.CodeAsync(response));
    }

    [Fact]
    public async Task Last_activity_is_written_once_a_minute_at_most()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        var (_, code) = await CreateAsync(admin);
        var studio = Studio(host);
        await studio.PairAsync(code, "1", Token);
        var paired = host.Time.Now;

        host.Time.Now += TimeSpan.FromSeconds(30);
        await studio.HelloAsync(Token);
        Assert.Equal(paired, await LastSeenAsync(host));

        host.Time.Now += TimeSpan.FromSeconds(30);
        await studio.HelloAsync(Token);
        Assert.Equal(host.Time.Now, await LastSeenAsync(host));
    }

    [Fact]
    public async Task Creating_and_revoking_ask_for_a_recent_code()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        var (id, _) = await CreateAsync(admin);
        host.Time.Now += TimeSpan.FromMinutes(11);

        var created = await admin.PostAsync("/api/devices", new { name = "Studio 2", kind = "encoder" });
        var revoked = await admin.DeleteAsync($"/api/devices/{id}");

        Assert.Equal("otp_code_required", await PortalClient.CodeAsync(created));
        Assert.Equal("otp_code_required", await PortalClient.CodeAsync(revoked));
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/devices")).StatusCode);
    }

    [Fact]
    public async Task Pairing_is_limited_per_address_without_blocking_logins()
    {
        await using var host = await PortalHost.StartAsync();
        var client = host.Client();
        for (var attempt = 0; attempt < LoginThrottle.MaxPerAddress; attempt++)
        {
            await client.PostAsync(PairPath, new { code = "AAAA-AAAA" });
        }

        var refused = await client.PostAsync(PairPath, new { code = "AAAA-AAAA" });

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.NotNull(refused.Headers.RetryAfter);
        await host.AdminAsync();
    }

    [Fact]
    public async Task Log_records_each_step_without_any_secret()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        var (id, code) = await CreateAsync(admin);
        var response = await host.Client().PostAsync(PairPath, new { code });
        var token = (await response.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("token").GetString()!;
        await admin.DeleteAsync($"/api/devices/{id}");

        await host.WithDbAsync(async db =>
        {
            var entries = await db.AuditEntries.Where(e => e.ObjectId == id).OrderBy(e => e.Id).ToListAsync(Token);
            Assert.Equal(["device.created", "device.paired", "device.revoked"], entries.Select(e => e.Action));
            var written = string.Join(' ', entries.Select(e => $"{e.ObjectLabel} {e.Before} {e.After}"));
            Assert.DoesNotContain(token, written, StringComparison.Ordinal);
            Assert.DoesNotContain(code.Replace("-", ""), written, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("", "encoder")]
    [InlineData("Studio", "inconnu")]
    public async Task Invalid_device_is_refused(string name, string kind)
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();

        var response = await admin.PostAsync("/api/devices", new { name, kind });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public void Route_rule_can_be_limited_to_a_kind_of_device()
    {
        Assert.True(new DeviceRequirement().IsAllowed(DeviceKind.Encoder));
        Assert.True(new DeviceRequirement(DeviceKind.AntennaLive).IsAllowed(DeviceKind.AntennaLive));
        Assert.False(new DeviceRequirement(DeviceKind.AntennaLive).IsAllowed(DeviceKind.Encoder));
    }

    private static StudioClient Studio(PortalHost host)
    {
        var http = host.Server.CreateClient();
        return new StudioClient(http);
    }

    private static async Task<(Guid Id, string Code)> CreateAsync(PortalClient admin, string kind = "antenna_live")
    {
        var response = await admin.PostAsync("/api/devices", new { name = "Studio 1", kind });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Token);
        return (body.GetProperty("id").GetGuid(), body.GetProperty("code").GetString()!);
    }

    private static async Task<DateTimeOffset?> LastSeenAsync(PortalHost host)
    {
        DateTimeOffset? seen = null;
        await host.WithDbAsync(async db => seen = (await db.Devices.SingleAsync(Token)).LastSeenAt);
        return seen;
    }
}
