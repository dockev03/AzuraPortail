using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AzuraPortail.Core.Access;
using Xunit;

namespace AzuraPortail.Api.Tests.Accounts;

public sealed class AccountTests
{
    private const string Email = "nouveau@example.test";

    [Fact]
    public async Task Invitation_link_works_once()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        var show = await host.AddShowAsync("Matinale");

        var created = await admin.PostAsync("/api/users", new
        {
            email = Email,
            name = "Nouveau",
            roles = new[] { new { role = "host", showId = show } },
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var link = (await ReadAsync(created)).GetProperty("link").GetString()!;
        Assert.StartsWith("https://portail.example/invitation#", link, StringComparison.Ordinal);
        var token = link.Split('#')[1];

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await host.Client().LoginAsync(Email, PortalHost.Password)).StatusCode);
        await AssertProblemAsync(await AcceptAsync(host, token, "motdepasse1234"), 400, "password_rejected");
        Assert.Equal(HttpStatusCode.NoContent, (await AcceptAsync(host, token)).StatusCode);
        await AssertProblemAsync(await AcceptAsync(host, token), 400, "invitation_invalid");

        var session = await (await host.SignInAsync(Email)).JsonAsync("/api/session");
        var role = Assert.Single(session.GetProperty("roles").EnumerateArray());
        Assert.Equal("host", role.GetProperty("role").GetString());
        Assert.Equal(show, role.GetProperty("showId").GetGuid());
    }

    [Fact]
    public async Task Simultaneous_uses_of_a_link_succeed_once()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        var token = await InviteAsync(admin);

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => AcceptAsync(host, token)));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Invitation_expires_after_48_hours()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        var token = await InviteAsync(admin);

        host.Time.Now += TimeSpan.FromHours(48);

        await AssertProblemAsync(await AcceptAsync(host, token), 400, "invitation_invalid");
    }

    [Fact]
    public async Task New_link_replaces_the_old_one_and_closes_sessions()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        var userId = await host.AddUserAsync(Email, otp: false);
        var client = await host.SignInAsync(Email);

        var first = await TokenAsync(await admin.PostAsync($"/api/users/{userId}/invitation"));
        var second = await TokenAsync(await admin.PostAsync($"/api/users/{userId}/invitation"));

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/session")).StatusCode);
        await AssertProblemAsync(await AcceptAsync(host, first), 400, "invitation_invalid");
        Assert.Equal(HttpStatusCode.NoContent,
            (await AcceptAsync(host, second, "Un-autre-choix-solide")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await host.Client().LoginAsync(Email, PortalHost.Password)).StatusCode);
    }

    [Fact]
    public async Task Disabled_or_deleted_account_is_out_at_once()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        var userId = await host.AddUserAsync(Email, otp: false);

        var client = await host.SignInAsync(Email);
        await admin.PutAsync($"/api/users/{userId}", new { name = "Nouveau", isActive = false });
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/session")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await host.Client().LoginAsync(Email, PortalHost.Password)).StatusCode);
        await AssertProblemAsync(
            await admin.PostAsync($"/api/users/{userId}/invitation"), 409, "account_disabled");

        await admin.PutAsync($"/api/users/{userId}", new { name = "Nouveau", isActive = true });
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/session")).StatusCode);
        client = await host.SignInAsync(Email);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/users/{userId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/session")).StatusCode);

        // L'adresse redevient libre.
        await InviteAsync(admin);
    }

    [Fact]
    public async Task Admin_can_close_the_sessions_of_someone()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        var userId = await host.AddUserAsync(Email, otp: false);
        var client = await host.SignInAsync(Email);

        Assert.Equal(HttpStatusCode.NoContent,
            (await admin.DeleteAsync($"/api/users/{userId}/sessions")).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/session")).StatusCode);
    }

    [Fact]
    public async Task Last_admin_cannot_be_removed_in_any_way()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, adminId) = await host.AdminAsync();

        // Un admin invité qui n'a jamais ouvert son lien ne suffit pas à prendre le relais.
        await InviteAsync(admin, "admin");

        // Ni un admin qui n'a pas encore activé la double authentification.
        await host.AddUserAsync("sans-otp@example.test", otp: false, new Grant(Role.Admin, null));

        var noRole = new { roles = Array.Empty<object>() };
        await AssertProblemAsync(await admin.DeleteAsync($"/api/users/{adminId}"), 409, "last_admin");
        await AssertProblemAsync(await admin.PutAsync($"/api/users/{adminId}/roles", noRole), 409, "last_admin");
        await AssertProblemAsync(
            await admin.PutAsync($"/api/users/{adminId}", new { name = "Admin", isActive = false }),
            409,
            "last_admin");
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/users")).StatusCode);

        await host.AddUserAsync("second@example.test", otp: true, new Grant(Role.Admin, null));
        Assert.Equal(HttpStatusCode.NoContent,
            (await admin.PutAsync($"/api/users/{adminId}/roles", noRole)).StatusCode);
    }

    [Fact]
    public async Task Two_admins_removing_each_other_leave_one()
    {
        await using var host = await PortalHost.StartAsync();
        var (first, firstId) = await host.AdminAsync();
        var secondId = await host.AddUserAsync("second@example.test", otp: true, new Grant(Role.Admin, null));
        var second = await host.SignInAsync("second@example.test");

        await Task.WhenAll(
            first.DeleteAsync($"/api/users/{secondId}"),
            second.DeleteAsync($"/api/users/{firstId}"));

        var alive = new[]
        {
            (await first.GetAsync("/api/users")).StatusCode,
            (await second.GetAsync("/api/users")).StatusCode,
        };
        Assert.Single(alive, HttpStatusCode.OK);
    }

    [Fact]
    public async Task Invalid_requests_are_refused_with_a_code()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, adminId) = await host.AdminAsync();
        var show = await host.AddShowAsync("Matinale");
        var roles = $"/api/users/{adminId}/roles";

        await AssertProblemAsync(await InviteRawAsync("pas-une-adresse"), 400, "invalid_request");
        await AssertProblemAsync(await InviteRawAsync("ADMIN@example.test"), 409, "email_taken");
        await AssertProblemAsync(await admin.PostAsync("/api/users", new { email = Email }), 400, "invalid_request");
        await AssertProblemAsync(await SetAsync("superuser", null), 400, "invalid_request");
        await AssertProblemAsync(await SetAsync("admin", show), 400, "invalid_roles");
        await AssertProblemAsync(await SetAsync("host", Guid.NewGuid()), 400, "invalid_roles");
        await AssertProblemAsync(await admin.DeleteAsync($"/api/users/{Guid.NewGuid()}"), 404, "not_found");

        Task<HttpResponseMessage> InviteRawAsync(string email) =>
            admin.PostAsync("/api/users", new { email, name = "Nom", roles = Array.Empty<object>() });

        Task<HttpResponseMessage> SetAsync(string role, Guid? showId) =>
            admin.PutAsync(roles, new { roles = new[] { new { role, showId } } });
    }

    [Fact]
    public async Task Roles_are_replaced_without_losing_the_kept_ones()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        var show = await host.AddShowAsync("Matinale");
        var userId = await host.AddUserAsync(
            Email, otp: false, new Grant(Role.Host, show), new Grant(Role.Editor, null));

        var response = await admin.PutAsync($"/api/users/{userId}/roles", new
        {
            roles = new object[]
            {
                new { role = "host", showId = show },
                new { role = "sales" },
                new { role = "sales" },
            },
        });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var session = await (await host.SignInAsync(Email)).JsonAsync("/api/session");
        Assert.Equal(["host", "sales"], session.GetProperty("roles").EnumerateArray()
            .Select(r => r.GetProperty("role").GetString()!).Order(StringComparer.Ordinal));
    }

    private static async Task<string> InviteAsync(PortalClient admin, string? role = null)
    {
        var roles = role is null ? [] : new[] { new { role } };
        return await TokenAsync(await admin.PostAsync("/api/users", new { email = Email, name = "Nouveau", roles }));
    }

    private static async Task<string> TokenAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadAsync(response)).GetProperty("link").GetString()!.Split('#')[1];
    }

    private static Task<HttpResponseMessage> AcceptAsync(
        PortalHost host,
        string token,
        string password = PortalHost.Password) =>
        host.Client().PostAsync("/api/invitations/accept", new { token, password });

    private static Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);

    private static async Task AssertProblemAsync(HttpResponseMessage response, int status, string code)
    {
        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal(code, await PortalClient.CodeAsync(response));
    }
}
