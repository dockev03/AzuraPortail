using System.Net;
using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Access;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AzuraPortail.Api.Tests.Accounts;

public sealed class SessionTests
{
    private const string Email = "chronique@example.test";

    [Fact]
    public async Task Cookie_is_protected_and_the_token_is_never_stored()
    {
        await using var host = await StartWithUserAsync();

        var response = await host.Client().LoginAsync(" Chronique@Example.TEST ", PortalHost.Password);

        var cookies = response.Headers.GetValues("Set-Cookie").ToList();
        Assert.Equal(2, cookies.Count);
        foreach (var header in cookies)
        {
            Assert.StartsWith("__Host-", header, StringComparison.Ordinal);
            foreach (var attribute in new[] { "secure", "httponly", "samesite=lax", "path=/" })
            {
                Assert.Contains("; " + attribute, header, StringComparison.OrdinalIgnoreCase);
            }
        }

        var cookie = cookies.Single(c => c.StartsWith(SessionAuthentication.CookieName, StringComparison.Ordinal));

        var token = cookie.Split(';')[0].Split('=', 2)[1];
        await host.WithDbAsync(async db =>
        {
            var session = await db.Sessions.SingleAsync(TestContext.Current.CancellationToken);
            Assert.Equal(32, session.TokenHash.Length);
            Assert.NotEqual(System.Text.Encoding.UTF8.GetBytes(token), session.TokenHash);
        });
    }

    [Fact]
    public async Task Same_answer_whether_the_account_exists_or_not()
    {
        await using var host = await StartWithUserAsync();

        var wrongPassword = await host.Client().LoginAsync(Email, "Mauvais-mot-de-passe");
        var unknown = await host.Client().LoginAsync("inconnu@example.test", "Mauvais-mot-de-passe");

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(wrongPassword.StatusCode, unknown.StatusCode);
        Assert.Equal("invalid_credentials", await PortalClient.CodeAsync(wrongPassword));
        Assert.Equal("invalid_credentials", await PortalClient.CodeAsync(unknown));
    }

    [Fact]
    public async Task Session_ends_after_12_hours()
    {
        await using var host = await StartWithUserAsync();
        var client = await host.SignInAsync(Email);

        host.Time.Now += TimeSpan.FromHours(12) - TimeSpan.FromSeconds(1);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/session")).StatusCode);
        host.Time.Now += TimeSpan.FromSeconds(1);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/session")).StatusCode);
    }

    [Fact]
    public async Task Logout_closes_this_session_only()
    {
        await using var host = await StartWithUserAsync();
        var client = await host.SignInAsync(Email);
        var otherDevice = await host.SignInAsync(Email);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/api/session")).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/session")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await otherDevice.GetAsync("/api/session")).StatusCode);
    }

    [Fact]
    public async Task Writes_need_the_csrf_token_of_the_session()
    {
        await using var host = await StartWithUserAsync();
        var client = await host.SignInAsync(Email);
        var otherToken = (await host.SignInAsync(Email)).Csrf;

        foreach (var csrf in new[] { null, "faux", otherToken })
        {
            client.Csrf = csrf;
            var refused = await client.DeleteAsync("/api/session");
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Equal("csrf_failed", await PortalClient.CodeAsync(refused));
        }

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/session")).StatusCode);
    }

    [Fact]
    public async Task Login_refuses_anything_but_json()
    {
        await using var host = await StartWithUserAsync();
        using var http = host.Server.CreateClient();
        using var form = new FormUrlEncodedContent([new("email", Email), new("password", PortalHost.Password)]);

        var response = await http.PostAsync("/api/session", form, TestContext.Current.CancellationToken);

        // Aucune route ne correspond à ce type de contenu : réponse générique de /api.
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Theory]
    [InlineData(Email)]
    [InlineData("inconnu@example.test")]
    public async Task Attempts_are_limited_per_account(string email)
    {
        await using var host = await StartWithUserAsync();
        var client = host.Client();
        for (var i = 0; i < LoginThrottle.MaxPerAccount; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.LoginAsync(email, "Mauvais")).StatusCode);
        }

        var blocked = await client.LoginAsync(email, PortalHost.Password);
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.Equal("too_many_attempts", await PortalClient.CodeAsync(blocked));

        host.Time.Now += LoginThrottle.Window;
        Assert.NotEqual(HttpStatusCode.TooManyRequests,
            (await client.LoginAsync(email, PortalHost.Password)).StatusCode);
    }

    [Theory]
    [InlineData("10.1.2.3", "203.0.113.7")]
    [InlineData("198.51.100.9", "198.51.100.9")]
    public async Task Visitor_address_is_only_taken_from_a_trusted_proxy(string peer, string expected)
    {
        await using var host = await PortalHost.StartAsync();

        var context = await host.Server.SendAsync(http =>
        {
            http.Connection.RemoteIpAddress = IPAddress.Parse(peer);
            http.Request.Headers["X-Forwarded-For"] = "203.0.113.7";
            http.Request.Path = "/health";
        }, TestContext.Current.CancellationToken);

        Assert.Equal(expected, context.Connection.RemoteIpAddress?.ToString());
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
    }

    private static async Task<PortalHost> StartWithUserAsync()
    {
        var host = await PortalHost.StartAsync();
        await host.AddUserAsync(Email, otp: false, new Grant(Role.Contributor, null));
        return host;
    }
}
