using System.Net;
using AzuraPortail.Core.Access;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AzuraPortail.Api.Tests.Accounts;

/// <summary>Commande appelée par le script d'installation.</summary>
public sealed class CreateAdminTests
{
    private const string Email = "premier@example.test";

    private static readonly string[] _install =
        [Email, "--station-name", "Ma Radio", "--time-zone", "Europe/Paris"];

    [Fact]
    public async Task Installation_creates_the_station_and_its_first_admin()
    {
        await using var host = await PortalHost.StartAsync(withStation: false);

        var (code, output) = await RunAsync(host, _install);

        Assert.Equal(0, code);
        Assert.StartsWith("https://portail.example/invitation#", output, StringComparison.Ordinal);
        await AcceptAsync(host, output);
        var session = await (await host.SignInAsync(Email)).JsonAsync("/api/session");
        Assert.True(session.GetProperty("otpSetupRequired").GetBoolean());
        await host.WithDbAsync(async db => Assert.Equal(
            "Ma Radio", (await db.Stations.SingleAsync(TestContext.Current.CancellationToken)).Name));
    }

    [Fact]
    public async Task Can_be_run_again_and_does_nothing_once_the_admin_is_in_service()
    {
        await using var host = await PortalHost.StartAsync(withStation: false);
        var (_, lost) = await RunAsync(host, _install);
        var (_, link) = await RunAsync(host, _install);
        Assert.NotEqual(lost, link);
        await AcceptAsync(host, link);

        Assert.Equal((0, string.Empty), await RunAsync(host, _install));
        Assert.Equal((0, string.Empty), await RunAsync(host, "autre@example.test"));

        await host.WithDbAsync(async db =>
        {
            Assert.Equal(1, await db.Stations.CountAsync(TestContext.Current.CancellationToken));
            Assert.Equal(1, await db.Users.CountAsync(TestContext.Current.CancellationToken));
        });
    }

    [Fact]
    public async Task New_link_is_only_for_an_existing_admin()
    {
        await using var host = await PortalHost.StartAsync();
        await host.AdminAsync();
        await host.AddUserAsync("chronique@example.test", otp: false, new Grant(Role.Contributor, null));

        Assert.Equal((1, string.Empty), await RunAsync(host, "chronique@example.test", "--new-link"));
        Assert.Equal((1, string.Empty), await RunAsync(host, "autre@example.test", "--new-link"));
        var (code, link) = await RunAsync(host, "admin@example.test", "--new-link");
        Assert.Equal(0, code);
        await AcceptAsync(host, link);
    }

    [Theory]
    [InlineData(1, Email)]
    [InlineData(1, Email, "--station-name", "Ma Radio", "--time-zone", "Mars/Olympus")]
    [InlineData(2)]
    [InlineData(2, "pas-une-adresse")]
    [InlineData(2, Email, "--inconnu")]
    [InlineData(2, Email, "--name")]
    public async Task Bad_input_changes_nothing(int expected, params string[] arguments)
    {
        await using var host = await PortalHost.StartAsync(withStation: false);

        Assert.Equal((expected, string.Empty), await RunAsync(host, arguments));

        await host.WithDbAsync(async db =>
            Assert.False(await db.Stations.AnyAsync(TestContext.Current.CancellationToken)));
    }

    private static async Task<(int Code, string Output)> RunAsync(PortalHost host, params string[] arguments)
    {
        await using var output = new StringWriter();
        var code = await CreateAdminCommand.RunAsync(
            host.Services, arguments, output, TextWriter.Null, TestContext.Current.CancellationToken);
        return (code, output.ToString().Trim());
    }

    private static async Task AcceptAsync(PortalHost host, string link)
    {
        var response = await host.Client().PostAsync(
            "/api/invitations/accept", new { token = link.Split('#')[1], password = PortalHost.Password });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }
}
