using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Accounts;
using AzuraPortail.Core.Audit;
using AzuraPortail.Infrastructure.Accounts;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Api.Tests.Accounts;

public sealed class OtpTests
{
    private const string Admin = "admin@example.test";

    private const string Email = "chronique@example.test";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task New_admin_gets_their_rights_by_activating_otp()
    {
        await using var host = await PortalHost.StartAsync();
        await host.AddUserAsync(Admin, otp: false, new Grant(Role.Admin, null));
        var client = await host.SignInAsync(Admin);
        var elsewhere = await host.SignInAsync(Admin);
        await AssertProblemAsync(await client.GetAsync("/api/users"), 403, "otp_setup_required");

        var setup = await ReadAsync(await client.PostAsync("/api/account/otp/setup"));
        host.Phones[Admin] = TestPhone.Scan(setup.GetProperty("secret").GetString()!);
        Assert.StartsWith("otpauth://totp/Test:admin%40example.test?", setup.GetProperty("uri").GetString(), StringComparison.Ordinal);
        await AssertProblemAsync(await ConfirmAsync(client, "000000"), 400, "otp_invalid");
        await AssertProblemAsync(await client.GetAsync("/api/users"), 403, "otp_setup_required");
        var confirmed = await ConfirmAsync(client, host.NextCode(Admin));

        Assert.Equal(OtpService.RecoveryCodeCount, Codes(await ReadAsync(confirmed)).Distinct().Count());
        Assert.True((await client.JsonAsync("/api/users"))[0].GetProperty("otpActive").GetBoolean());
        Assert.Equal(HttpStatusCode.Unauthorized, (await elsewhere.GetAsync("/api/session")).StatusCode);

        // Le secret et les codes ne sont pas lisibles en base.
        await host.WithDbAsync(async db =>
        {
            var stored = (await db.UserOtps.AsNoTracking().SingleAsync(Token)).Secret!;
            Assert.Equal(-1, stored.AsSpan().IndexOf(host.Phones[Admin].Secret));
            Assert.All(await db.RecoveryCodes.AsNoTracking().ToListAsync(Token), c => Assert.Equal(32, c.CodeHash.Length));
        });
    }

    [Fact]
    public async Task Password_alone_opens_nothing_but_the_code_prompt()
    {
        await using var host = await PortalHost.StartAsync();
        await host.AddUserAsync(Admin, otp: true, new Grant(Role.Admin, null));
        var client = host.Client();
        await client.LoginAsync(Admin, PortalHost.Password);

        var session = await client.JsonAsync("/api/session");
        Assert.True(session.GetProperty("otpPending").GetBoolean());
        Assert.Empty(session.GetProperty("roles").EnumerateArray());

        var id = Guid.NewGuid().ToString();
        var routes = host.Services.GetServices<EndpointDataSource>().SelectMany(s => s.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(r => r.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>() is null)
            .SelectMany(r => r.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Select(m => (Method: m, Route: r)))
            .Where(r => !r.Route.RoutePattern.RawText!.StartsWith("/api/session", StringComparison.Ordinal))
            // Les routes du studio ignorent la session : voir DeviceTests.
            .Where(r => !r.Route.RoutePattern.RawText!.StartsWith("/api/studio/", StringComparison.Ordinal))
            // La facturation aussi : sa clé seule l'ouvre (AdProofTests).
            .Where(r => !r.Route.RoutePattern.RawText!.StartsWith("/api/billing/", StringComparison.Ordinal))
            .ToList();
        Assert.NotEmpty(routes);
        foreach (var (method, route) in routes)
        {
            var path = route.RoutePattern.RawText!.Replace("{id:guid}", id, StringComparison.Ordinal)
                .Replace("{blockKey:guid}", id, StringComparison.Ordinal)
                .Replace("{spotId:guid}", id, StringComparison.Ordinal)
                .Replace("{partId:guid}", id, StringComparison.Ordinal)
                .Replace("{campaignId:guid}", id, StringComparison.Ordinal)
                .Replace("{commentId:guid}", id, StringComparison.Ordinal)
                .Replace("{airingId:guid}", id, StringComparison.Ordinal)
                .Replace("{itemId:guid}", id, StringComparison.Ordinal);
            await AssertProblemAsync(
                await client.SendAsync(new HttpMethod(method), path, method is "POST" or "PUT" ? new { } : null),
                403,
                "otp_required");
        }

        host.Time.Now += SessionService.PendingLifetime;
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/session")).StatusCode);
    }

    [Fact]
    public async Task Code_opens_a_full_session()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();

        Assert.False((await admin.JsonAsync("/api/session")).GetProperty("otpPending").GetBoolean());
        host.Time.Now += SessionService.Lifetime - TimeSpan.FromSeconds(1);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/users")).StatusCode);
        host.Time.Now += TimeSpan.FromSeconds(1);
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync("/api/users")).StatusCode);
    }

    [Fact]
    public async Task Code_works_once_even_when_sent_twice_at_the_same_time()
    {
        await using var host = await PortalHost.StartAsync();
        await host.AddUserAsync(Admin, otp: true, new Grant(Role.Admin, null));
        var clients = new List<PortalClient>();
        for (var i = 0; i < 4; i++)
        {
            clients.Add(host.Client());
            await clients[i].LoginAsync(Admin, PortalHost.Password);
        }

        var code = host.NextCode(Admin);
        var responses = await Task.WhenAll(clients.Select(c => c.SendCodeAsync(code)));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.NoContent);
        foreach (var refused in responses.Where(r => r.StatusCode != HttpStatusCode.NoContent))
        {
            await AssertProblemAsync(refused, 400, "otp_invalid");
        }
    }

    [Fact]
    public async Task Failures_block_even_the_right_code_across_sessions()
    {
        await using var host = await PortalHost.StartAsync();
        await host.AddUserAsync(Admin, otp: true, new Grant(Role.Admin, null));
        var client = host.Client();
        await client.LoginAsync(Admin, PortalHost.Password);
        for (var i = 0; i < 4; i++)
        {
            await AssertProblemAsync(await client.SendCodeAsync("0000000"), 400, "otp_invalid");
        }

        var blocked = await client.SendCodeAsync("0000000");
        await AssertProblemAsync(blocked, 429, "otp_blocked");
        Assert.Equal(TimeSpan.FromMinutes(1), blocked.Headers.RetryAfter?.Delta);
        await client.LoginAsync(Admin, PortalHost.Password);
        await AssertProblemAsync(await client.SendCodeAsync(host.NextCode(Admin)), 429, "otp_blocked");

        host.Time.Now += TimeSpan.FromMinutes(1);
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendCodeAsync(host.NextCode(Admin))).StatusCode);
    }

    [Fact]
    public async Task Recovery_code_works_once_and_new_codes_replace_the_old_ones()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        var codes = Codes(await ReadAsync(await admin.PostAsync("/api/account/otp/recovery-codes")));
        var client = host.Client();
        await client.LoginAsync(Admin, PortalHost.Password);

        Assert.Equal(HttpStatusCode.NoContent,
            (await client.SendCodeAsync(codes[0].Replace('-', ' ').ToLowerInvariant())).StatusCode);
        Assert.Equal(9, (await client.JsonAsync("/api/account/otp")).GetProperty("recoveryCodesLeft").GetInt32());
        await AssertProblemAsync(await client.SendCodeAsync(codes[0]), 400, "otp_invalid");

        await client.PostAsync("/api/account/otp/recovery-codes");
        await AssertProblemAsync(await client.SendCodeAsync(codes[1]), 400, "otp_invalid");
        await AssertLoggedAsync(host, AuditActions.RecoveryCodeUsed, AuditActions.RecoveryCodesRenewed);
    }

    [Fact]
    public async Task Sensitive_actions_need_a_recent_code_even_on_a_trusted_device()
    {
        await using var host = await PortalHost.StartAsync();
        await host.AddUserAsync(Admin, otp: true, new Grant(Role.Admin, null));
        var client = host.Client();
        await client.LoginAsync(Admin, PortalHost.Password);
        await client.SendCodeAsync(host.NextCode(Admin), trustDevice: true);
        Assert.NotNull(client.Trusted);

        // Connexion suivante : pas de code, tous les droits en lecture, aucune action sensible.
        await client.LoginAsync(Admin, PortalHost.Password);
        Assert.False((await client.JsonAsync("/api/session")).GetProperty("otpPending").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/users")).StatusCode);
        var id = Guid.NewGuid();
        (string Method, string Path)[] sensitive =
        [
            ("POST", "/api/users"), ("PUT", $"/api/users/{id}"), ("PUT", $"/api/users/{id}/roles"),
            ("DELETE", $"/api/users/{id}"), ("POST", $"/api/users/{id}/invitation"),
            ("DELETE", $"/api/users/{id}/sessions"), ("DELETE", $"/api/users/{id}/otp"),
            ("POST", "/api/account/otp/setup"), ("POST", "/api/account/otp/confirm"),
            ("POST", "/api/account/otp/recovery-codes"), ("DELETE", "/api/account/otp"),
        ];
        await AssertSensitiveAsync("otp_code_required");

        await client.SendCodeAsync(host.NextCode(Admin));
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/users/{id}")).StatusCode);
        host.Time.Now += SessionService.RecentCode;
        await AssertSensitiveAsync("otp_code_required");

        async Task AssertSensitiveAsync(string code)
        {
            foreach (var (method, path) in sensitive)
            {
                await AssertProblemAsync(
                    await client.SendAsync(new HttpMethod(method), path, method == "DELETE" ? null : new { }), 403, code);
            }
        }
    }

    [Fact]
    public async Task Trusted_device_ends_after_30_days_or_when_revoked()
    {
        await using var host = await PortalHost.StartAsync();
        await host.AddUserAsync(Admin, otp: true, new Grant(Role.Admin, null));
        await host.AddUserAsync(Email, otp: true);
        var client = host.Client();
        await client.LoginAsync(Admin, PortalHost.Password);
        await client.SendCodeAsync(host.NextCode(Admin), trustDevice: true);

        // Le jeton ne vaut que pour son compte.
        var other = host.Client();
        other.Trusted = client.Trusted;
        await other.LoginAsync(Email, PortalHost.Password);
        Assert.True(await IsPendingAsync(other));
        await other.SendCodeAsync(host.NextCode(Email));

        var device = Assert.Single((await client.JsonAsync("/api/account/otp"))
            .GetProperty("trustedDevices").EnumerateArray()).GetProperty("id").GetGuid();
        await AssertProblemAsync(await other.DeleteAsync($"/api/account/otp/trusted-devices/{device}"), 404, "not_found");

        host.Time.Now += TrustedDeviceService.Lifetime - TimeSpan.FromMinutes(1);
        await client.LoginAsync(Admin, PortalHost.Password);
        Assert.False(await IsPendingAsync(client));
        host.Time.Now += TimeSpan.FromMinutes(1);
        await client.LoginAsync(Admin, PortalHost.Password);
        Assert.True(await IsPendingAsync(client));

        await client.SendCodeAsync(host.NextCode(Admin), trustDevice: true);
        device = Assert.Single((await client.JsonAsync("/api/account/otp"))
            .GetProperty("trustedDevices").EnumerateArray()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent,
            (await client.DeleteAsync($"/api/account/otp/trusted-devices/{device}")).StatusCode);
        await client.LoginAsync(Admin, PortalHost.Password);
        Assert.True(await IsPendingAsync(client));
    }

    [Fact]
    public async Task New_password_keeps_otp_but_forgets_trusted_devices()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        var userId = await host.AddUserAsync(Email, otp: true);
        var client = host.Client();
        await client.LoginAsync(Email, PortalHost.Password);
        await client.SendCodeAsync(host.NextCode(Email), trustDevice: true);

        await admin.PostAsync($"/api/users/{userId}/invitation");

        await client.LoginAsync(Email, PortalHost.Password);
        Assert.True(await IsPendingAsync(client));
    }

    [Fact]
    public async Task Otp_can_be_disabled_only_when_no_role_requires_it()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        await host.AddUserAsync(Email, otp: true, new Grant(Role.Contributor, null));
        var client = await host.SignInAsync(Email);

        await AssertProblemAsync(await admin.DeleteAsync("/api/account/otp"), 409, "otp_mandatory");
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/api/account/otp")).StatusCode);

        await client.LoginAsync(Email, PortalHost.Password);
        Assert.False(await IsPendingAsync(client));
        await AssertProblemAsync(await client.DeleteAsync("/api/account/otp"), 409, "otp_not_active");
        await AssertLoggedAsync(host, AuditActions.OtpEnabled, AuditActions.OtpDisabled);
    }

    [Fact]
    public async Task New_phone_replaces_the_old_one_only_once_confirmed()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        var setup = await ReadAsync(await admin.PostAsync("/api/account/otp/setup"));

        // Tant que rien n'est confirmé, l'ancien téléphone marche.
        admin = await host.SignInAsync(Admin);
        var old = host.Phones[Admin];
        host.Phones[Admin] = TestPhone.Scan(setup.GetProperty("secret").GetString()!);
        Assert.Equal(HttpStatusCode.OK, (await ConfirmAsync(admin, host.NextCode(Admin))).StatusCode);

        await host.SignInAsync(Admin);
        host.Phones[Admin] = old;
        await AssertProblemAsync(await admin.SendCodeAsync(host.NextCode(Admin)), 400, "otp_invalid");
    }

    [Fact]
    public async Task Another_admin_resets_a_lost_phone()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, adminId) = await host.AdminAsync();
        var userId = await host.AddUserAsync("second@example.test", otp: true, new Grant(Role.Admin, null));
        var second = await host.SignInAsync("second@example.test");
        await host.RunJobsAsync();
        host.Mail.Sent.Clear();

        await AssertProblemAsync(await admin.DeleteAsync($"/api/users/{adminId}/otp"), 409, "otp_self_reset");
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/users/{userId}/otp")).StatusCode);
        await AssertProblemAsync(await admin.DeleteAsync($"/api/users/{userId}/otp"), 409, "otp_not_active");

        Assert.Equal(HttpStatusCode.Unauthorized, (await second.GetAsync("/api/session")).StatusCode);
        await second.LoginAsync("second@example.test", PortalHost.Password);
        Assert.True((await second.JsonAsync("/api/session")).GetProperty("otpSetupRequired").GetBoolean());
        await host.RunJobsAsync();
        var mail = Assert.Single(host.Mail.Sent);
        Assert.Equal(
            ("second@example.test", "Test : Double authentification réinitialisée"), (mail.To, mail.Subject));
        await host.WithDbAsync(async db =>
        {
            var entry = await db.AuditEntries.SingleAsync(e => e.Action == AuditActions.OtpReset, Token);
            Assert.Equal((adminId, userId), (entry.ActorId, entry.ObjectId));
            Assert.False(await db.RecoveryCodes.AnyAsync(c => c.UserId == userId, Token));
        });
    }

    [Fact]
    public async Task Two_admins_resetting_each_other_leave_one_in_service()
    {
        await using var host = await PortalHost.StartAsync();
        var (first, firstId) = await host.AdminAsync();
        var secondId = await host.AddUserAsync("second@example.test", otp: true, new Grant(Role.Admin, null));
        var second = await host.SignInAsync("second@example.test");

        await Task.WhenAll(
            first.DeleteAsync($"/api/users/{secondId}/otp"),
            second.DeleteAsync($"/api/users/{firstId}/otp"));

        await host.WithDbAsync(async db => Assert.Equal(1, await db.UserOtps.CountAsync(Token)));
    }

    [Fact]
    public async Task Only_admin_gets_back_in_from_the_server()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        await host.RunJobsAsync();
        host.Mail.Sent.Clear();

        Assert.Equal(2, await ResetAsync(host));
        Assert.Equal(1, await ResetAsync(host, "inconnu@example.test"));
        Assert.Equal(0, await ResetAsync(host, " Admin@Example.TEST"));
        Assert.Equal(1, await ResetAsync(host, Admin));

        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync("/api/session")).StatusCode);
        await admin.LoginAsync(Admin, PortalHost.Password);
        var setup = await ReadAsync(await admin.PostAsync("/api/account/otp/setup"));
        host.Phones[Admin] = TestPhone.Scan(setup.GetProperty("secret").GetString()!);
        Assert.Equal(HttpStatusCode.OK, (await ConfirmAsync(admin, host.NextCode(Admin))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/users")).StatusCode);
        await host.RunJobsAsync();
        Assert.Contains(host.Mail.Sent, m => m.To == Admin && m.Subject.Contains("réinitialisée", StringComparison.Ordinal));
        await host.WithDbAsync(async db => Assert.Null(
            (await db.AuditEntries.SingleAsync(e => e.Action == AuditActions.OtpReset, Token)).ActorId));
    }

    private static Task<int> ResetAsync(PortalHost host, params string[] arguments) =>
        ResetOtpCommand.RunAsync(host.Services, arguments, TextWriter.Null, Token);

    private static Task<HttpResponseMessage> ConfirmAsync(PortalClient client, string code) =>
        client.PostAsync("/api/account/otp/confirm", new { code });

    private static async Task<bool> IsPendingAsync(PortalClient client) =>
        (await client.JsonAsync("/api/session")).GetProperty("otpPending").GetBoolean();

    private static List<string> Codes(JsonElement body) =>
        [.. body.GetProperty("recoveryCodes").EnumerateArray().Select(c => c.GetString()!)];

    private static Task AssertLoggedAsync(PortalHost host, params string[] actions) => host.WithDbAsync(async db =>
    {
        var logged = await db.AuditEntries.Select(e => e.Action).ToListAsync(Token);
        Assert.All(actions, action => Assert.Contains(action, logged));
    });

    private static Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response.Content.ReadFromJsonAsync<JsonElement>(Token);
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, int status, string code)
    {
        Assert.Equal((response.RequestMessage?.RequestUri, status), (response.RequestMessage?.RequestUri, (int)response.StatusCode));
        Assert.Equal(code, await PortalClient.CodeAsync(response));
    }
}
