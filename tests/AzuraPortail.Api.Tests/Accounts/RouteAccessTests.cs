using System.Net;
using AzuraPortail.Api.Accounts;
using AzuraPortail.Api.Billing;
using AzuraPortail.Api.Devices;
using AzuraPortail.Core.Access;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Api.Tests.Accounts;

public sealed class RouteAccessTests
{
    private static readonly string[] _openRoutes =
    [
        "/api/branding",
        "/api/branding/{kind}",
        "/api/calendar/{token}.ics",
        "/api/invitations/accept",
        "/api/public/schedule",
        "/api/session",
        "/api/studio/v1/pair",
        "/api/theme.css",
        "/api/{**path}",
        "/health",
        "/health/worker",
        "{*path:nonfile}",
    ];

    public static TheoryData<string, string> AdminRoutes()
    {
        var id = Guid.NewGuid();
        return new()
        {
            { "GET", "/api/users" },
            { "POST", "/api/users" },
            { "PUT", $"/api/users/{id}" },
            { "PUT", $"/api/users/{id}/roles" },
            { "DELETE", $"/api/users/{id}" },
            { "POST", $"/api/users/{id}/invitation" },
            { "DELETE", $"/api/users/{id}/sessions" },
            { "DELETE", $"/api/users/{id}/otp" },
            { "POST", "/api/shows" },
            { "PUT", $"/api/shows/{id}" },
            { "PUT", $"/api/shows/{id}/members" },
            { "PUT", $"/api/shows/{id}/image" },
            { "DELETE", $"/api/shows/{id}/image" },
            { "GET", $"/api/shows/{id}/policies" },
            { "PUT", $"/api/shows/{id}/policies" },
            { "GET", "/api/audit" },
            { "GET", "/api/audit/actions" },
            { "GET", "/api/audit/export" },
            { "GET", "/api/settings/station" },
            { "PUT", "/api/settings/station" },
            { "PUT", "/api/settings/archive" },
            { "POST", "/api/settings/theme/preview" },
            { "PUT", "/api/settings/theme" },
            { "DELETE", "/api/settings/theme" },
            { "PUT", "/api/settings/images/logo-light" },
            { "DELETE", "/api/settings/images/logo-light" },
            { "GET", "/api/settings/setup" },
            { "PUT", "/api/settings/setup/steps/admin" },
            { "PUT", "/api/settings/setup/dismissed" },
            { "POST", "/api/settings/setup/tests/azuracast" },
            { "POST", "/api/settings/setup/tests/mail" },
            { "GET", "/api/devices" },
            { "POST", "/api/devices" },
            { "DELETE", $"/api/devices/{id}" },
            { "GET", "/api/api-keys" },
            { "POST", "/api/api-keys" },
            { "DELETE", $"/api/api-keys/{id}" },
        };
    }

    [Fact]
    public async Task Every_route_declares_its_access_rule()
    {
        await using var factory = new PortalFactory("Host=127.0.0.1;Port=1;Username=nobody");
        var routes = factory.Services.GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .ToList();

        var open = routes.Where(r => r.Metadata.GetMetadata<IAllowAnonymous>() is not null).ToList();
        var undeclared = routes.Except(open).Where(r => !r.Metadata
            .GetOrderedMetadata<AuthorizationPolicy>()
            .Any(policy => policy.Requirements.Any(r => r is AccessRequirement or DeviceRequirement or ApiKeyRequirement)));

        Assert.Empty(undeclared.Select(r => r.DisplayName));
        Assert.Equal(_openRoutes, open.Select(r => r.RoutePattern.RawText!).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Admin_routes_are_closed_to_everyone_else()
    {
        await using var host = await PortalHost.StartAsync();
        await host.AddUserAsync("manager@example.test", otp: true, new Grant(Role.StationManager, null));
        await host.AddUserAsync("new-admin@example.test", otp: false, new Grant(Role.Admin, null));
        var anonymous = host.Client();
        var manager = await host.SignInAsync("manager@example.test");
        await host.AddUserAsync("admin@example.test", otp: true, new Grant(Role.Admin, null));
        var passwordOnly = host.Client();
        await passwordOnly.LoginAsync("admin@example.test", PortalHost.Password);
        var adminWithoutOtp = await host.SignInAsync("new-admin@example.test");

        foreach (var row in AdminRoutes())
        {
            var (method, path) = row.Data;
            await AssertRefusedAsync(anonymous, HttpStatusCode.Unauthorized, "unauthenticated");
            await AssertRefusedAsync(manager, HttpStatusCode.Forbidden, "forbidden");
            await AssertRefusedAsync(adminWithoutOtp, HttpStatusCode.Forbidden, "otp_setup_required");
            await AssertRefusedAsync(passwordOnly, HttpStatusCode.Forbidden, "otp_required");

            async Task AssertRefusedAsync(PortalClient client, HttpStatusCode status, string code)
            {
                var response = await client.SendAsync(
                    new HttpMethod(method), path, method is "POST" or "PUT" ? new { } : null);
                Assert.Equal((path, status), (path, response.StatusCode));
                Assert.Equal(code, await PortalClient.CodeAsync(response));
            }
        }
    }

    [Fact]
    public async Task Without_otp_an_admin_only_reaches_their_own_session()
    {
        await using var host = await PortalHost.StartAsync();
        await host.AddUserAsync("new-admin@example.test", otp: false, new Grant(Role.Admin, null));
        var client = await host.SignInAsync("new-admin@example.test");

        Assert.True((await client.JsonAsync("/api/session")).GetProperty("otpSetupRequired").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/shows")).StatusCode);
    }

    [Fact]
    public async Task Contributor_cannot_reach_another_show()
    {
        await using var host = await PortalHost.StartAsync();
        var own = await host.AddShowAsync("Matinale");
        var other = await host.AddShowAsync("Nocturne");
        await host.AddUserAsync("chronique@example.test", otp: false, new Grant(Role.Contributor, own));
        var client = await host.SignInAsync("chronique@example.test");

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/shows/{own}")).StatusCode);
        var refused = await client.GetAsync($"/api/shows/{other}");
        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        Assert.Equal("not_found", await PortalClient.CodeAsync(refused));
        var visible = Assert.Single((await client.JsonAsync("/api/shows")).EnumerateArray());
        Assert.Equal(own, visible.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Removed_right_applies_to_the_next_request()
    {
        await using var host = await PortalHost.StartAsync();
        var show = await host.AddShowAsync("Matinale");
        var userId = await host.AddUserAsync(
            "chronique@example.test", otp: false, new Grant(Role.Contributor, show));
        var client = await host.SignInAsync("chronique@example.test");
        var (admin, _) = await host.AdminAsync();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/shows/{show}")).StatusCode);

        var change = await admin.PutAsync($"/api/users/{userId}/roles", new { roles = Array.Empty<object>() });

        Assert.Equal(HttpStatusCode.NoContent, change.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/shows/{show}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/session")).StatusCode);
    }

    [Fact]
    public async Task Admin_manages_shows()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();

        Assert.Equal(HttpStatusCode.Created,
            (await admin.PostAsync("/api/shows", new { name = "Météo", kind = "segment" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PostAsync("/api/shows", new { name = "Météo", kind = "jingle" })).StatusCode);
        var show = Assert.Single((await admin.JsonAsync("/api/shows")).EnumerateArray());
        Assert.Equal("segment", show.GetProperty("kind").GetString());
        Assert.True(show.GetProperty("isActive").GetBoolean());
        var id = show.GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.NoContent,
            (await admin.PutAsync($"/api/shows/{id}", new { name = "Flash info", kind = "segment", isActive = false }))
                .StatusCode);
        var updated = await admin.JsonAsync($"/api/shows/{id}");
        Assert.Equal("Flash info", updated.GetProperty("name").GetString());
        Assert.False(updated.GetProperty("isActive").GetBoolean());
    }
}
