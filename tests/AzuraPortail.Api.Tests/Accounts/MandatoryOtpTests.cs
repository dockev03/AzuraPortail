using System.Net;
using AzuraPortail.Core.Access;
using AzuraPortail.Infrastructure.Accounts;
using Xunit;

namespace AzuraPortail.Api.Tests.Accounts;

/// <summary>SOC-05 : aucune route ne laisse un admin ou un responsable d'antenne agir sans OTP.</summary>
public sealed class MandatoryOtpTests
{
    /// <summary>Le strict nécessaire pour saisir son code.</summary>
    private static readonly string[] _pendingRoutes =
        ["DELETE /api/session", "GET /api/session", "POST /api/session/otp"];

    /// <summary>Le strict nécessaire pour activer son OTP.</summary>
    private static readonly string[] _enrolmentRoutes =
    [
        .. _pendingRoutes,
        "DELETE /api/account/otp/",
        "DELETE /api/account/otp/trusted-devices/{id:guid}",
        "GET /api/account/otp/",
        "POST /api/account/otp/confirm",
        "POST /api/account/otp/recovery-codes",
        "POST /api/account/otp/setup",
    ];

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Password_alone_reaches_nothing_but_the_code_prompt(string environment)
    {
        await using var host = await PortalHost.StartAsync(environment: environment);
        var show = await host.AddShowAsync("Matinale");

        foreach (var (email, grants) in Personas(show))
        {
            await host.AddUserAsync(email, otp: true, grants);
            var client = host.Client();
            await client.LoginAsync(email, PortalHost.Password);

            await AssertEverythingElseRefusedAsync(host, client, _pendingRoutes, "otp_required");
        }
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Without_otp_nothing_opens_but_its_activation(string environment)
    {
        await using var host = await PortalHost.StartAsync(environment: environment);
        var show = await host.AddShowAsync("Matinale");

        foreach (var (email, grants) in Personas(show))
        {
            await host.AddUserAsync(email, otp: false, grants);
            var client = await host.SignInAsync(email);

            await AssertEverythingElseRefusedAsync(host, client, _enrolmentRoutes, "otp_setup_required");
        }
    }

    [Theory]
    [InlineData(Role.Admin)]
    [InlineData(Role.StationManager)]
    public async Task Role_given_during_a_session_closes_it_at_the_next_request(Role role)
    {
        await using var host = await PortalHost.StartAsync();
        var userId = await host.AddUserAsync("chronique@example.test", otp: false);
        var client = await host.SignInAsync("chronique@example.test");
        var (admin, _) = await host.AdminAsync();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/shows")).StatusCode);

        var change = await admin.PutAsync(
            $"/api/users/{userId}/roles", new { roles = new[] { new { role = Name(role), showId = (Guid?)null } } });

        Assert.Equal(HttpStatusCode.NoContent, change.StatusCode);
        await AssertEverythingElseRefusedAsync(host, client, _enrolmentRoutes, "otp_setup_required");
    }

    [Fact]
    public async Task Sensitive_routes_are_the_documented_ones_and_each_asks_for_a_recent_code()
    {
        string[] expected =
        [
            "DELETE /api/account/otp/",
            "DELETE /api/api-keys/{id:guid}",
            "DELETE /api/devices/{id:guid}",
            "DELETE /api/users/{id:guid}",
            "DELETE /api/users/{id:guid}/otp",
            "DELETE /api/users/{id:guid}/sessions",
            "POST /api/account/otp/confirm",
            "POST /api/account/otp/recovery-codes",
            "POST /api/account/otp/setup",
            "POST /api/ad-rules/{sector}/confirm",
            "POST /api/api-keys/",
            "POST /api/devices/",
            "POST /api/users/",
            "POST /api/users/{id:guid}/invitation",
            "PUT /api/ad-rules/{sector}",
            "PUT /api/shows/{id:guid}/members",
            "PUT /api/shows/{id:guid}/policies",
            "PUT /api/users/{id:guid}",
            "PUT /api/users/{id:guid}/roles",
        ];
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        host.Time.Now += SessionService.RecentCode;

        var sensitive = RouteCatalog.Protected(host.Services, ApiErrors.OtpCodeRequired);

        Assert.Equal(expected, sensitive.Select(r => r.ToString()));
        foreach (var route in sensitive)
        {
            var response = await admin.SendAsync(
                new HttpMethod(route.Method), route.Path, route.Method is "POST" or "PUT" ? new { } : null);
            Assert.Equal(
                (route.ToString(), HttpStatusCode.Forbidden, ApiErrors.OtpCodeRequired),
                (route.ToString(), response.StatusCode, await PortalClient.CodeAsync(response)));
        }
    }

    /// <summary>Les rôles qui exigent l'OTP, seuls, limités à une émission ou cumulés avec d'autres.</summary>
    private static (string Email, Grant[] Grants)[] Personas(Guid show) =>
    [
        ("admin@example.test", [new(Role.Admin, null)]),
        ("antenne@example.test", [new(Role.StationManager, null)]),
        ("antenne-emission@example.test", [new(Role.StationManager, show)]),
        ("cumul@example.test",
        [
            new(Role.Contributor, null), new(Role.Editor, null), new(Role.Host, null),
            new(Role.MusicProgrammer, null), new(Role.Sales, null), new(Role.StationManager, show),
        ]),
    ];

    private static string Name(Role role) => role == Role.Admin ? "admin" : "station_manager";

    private static async Task AssertEverythingElseRefusedAsync(
        PortalHost host, PortalClient client, string[] allowed, string code)
    {
        var routes = RouteCatalog.Protected(host.Services);
        Assert.True(routes.Count > 200, $"Seulement {routes.Count} routes lues.");
        Assert.Empty(allowed.Except(routes.Select(r => r.ToString())));
        var failures = new List<string>();

        foreach (var route in routes.Where(r => !allowed.Contains(r.ToString())))
        {
            var response = await client.SendAsync(
                new HttpMethod(route.Method), route.Path, route.Method is "POST" or "PUT" or "PATCH" ? new { } : null);

            // Les routes des appareils et de la facturation ignorent les sessions.
            var actual = (response.StatusCode, Code: await PortalClient.CodeAsync(response));
            if (actual != (HttpStatusCode.Forbidden, code)
                && actual != (HttpStatusCode.Unauthorized, "unauthenticated"))
            {
                failures.Add($"{route} : {(int)actual.StatusCode} {actual.Code}");
            }
        }

        Assert.Empty(failures);
    }
}
