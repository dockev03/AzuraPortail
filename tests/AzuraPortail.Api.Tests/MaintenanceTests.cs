using System.Net;
using System.Reflection;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Accounts;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Playout;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Mail;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Api.Tests;

/// <summary>Commandes que lance azuraportail.sh. Le script lui-même est essayé par deploy/tests/scenario.sh.</summary>
public sealed class MaintenanceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Update_is_refused_during_a_live_and_when_azuracast_is_silent()
    {
        var azuraCast = DispatchProxy.Create<IAzuraCastClient, FakeAzuraCast>();
        var state = (FakeAzuraCast)azuraCast;
        await using var host = await PortalHost.StartAsync(configure: services => services.AddSingleton(azuraCast));

        Assert.Equal(0, await RunAsync(host, "update-check"));
        state.Live = true;
        Assert.Equal(1, await RunAsync(host, "update-check"));
        state.Live = false;
        state.Error = AzuraCastErrors.Unreachable;
        Assert.Equal(1, await RunAsync(host, "update-check"));
        state.Error = AzuraCastErrors.NotConfigured;
        Assert.Equal(0, await RunAsync(host, "update-check"));

        await host.WithDbAsync(async db =>
        {
            db.LiveSessions.Add(new LiveSession
            {
                StationId = await db.Stations.Select(s => s.Id).SingleAsync(Token),
                StartedAt = host.Time.Now,
                Source = LiveSource.Studio,
            });
            await db.SaveChangesAsync(Token);
        });
        Assert.Equal(1, await RunAsync(host, "update-check"));
    }

    [Fact]
    public async Task Database_from_a_newer_version_is_recognised()
    {
        await using var host = await PortalHost.StartAsync();
        Assert.Equal(0, await RunAsync(host, "schema-check"));

        await host.WithDbAsync(db => db.Database.ExecuteSqlRawAsync(
            """INSERT INTO "__EFMigrationsHistory" VALUES ('99990101000000_Future', '10.0.0')""", Token));
        Assert.Equal(1, await RunAsync(host, "schema-check"));
    }

    [Fact]
    public async Task Restored_database_reopens_no_access_and_sends_no_old_mail()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, id) = await host.AdminAsync();
        await host.WithDbAsync(async db =>
        {
            var station = await db.Stations.Select(s => s.Id).SingleAsync(Token);
            db.TrustedDevices.Add(new TrustedDevice
            {
                StationId = station,
                UserId = id,
                TokenHash = new byte[32],
                Name = "Firefox",
                ExpiresAt = host.Time.Now.AddDays(30),
            });
            await db.SaveChangesAsync(Token);
        });
        var invited = await admin.PostAsync(
            "/api/users",
            new { email = "new@example.test", name = "New", roles = new[] { new { role = "admin", showId = (Guid?)null } } });
        await host.WithDbAsync(async db =>
        {
            Assert.True(await db.Invitations.AnyAsync(Token), await invited.Content.ReadAsStringAsync(Token));
            Assert.True(await db.Jobs.AnyAsync(j => j.Type == SendMail.Type, Token));
        });

        Assert.Equal(0, await RunAsync(host, "after-restore"));

        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync("/api/users")).StatusCode);
        await host.WithDbAsync(async db =>
        {
            Assert.False(await db.Sessions.AnyAsync(Token));
            Assert.False(await db.TrustedDevices.AnyAsync(Token));
            Assert.False(await db.Invitations.AnyAsync(Token));
            Assert.False(await db.Jobs.AnyAsync(j => j.Type == SendMail.Type, Token));
            Assert.Null((await db.AuditEntries.SingleAsync(e => e.Action == AuditActions.StationDataRestored, Token)).ActorId);
        });

        // L'OTP reste exigé : le mot de passe seul n'ouvre toujours rien.
        var again = host.Client();
        await again.LoginAsync("admin@example.test", PortalHost.Password);
        Assert.Equal(HttpStatusCode.Forbidden, (await again.GetAsync("/api/users")).StatusCode);
    }

    [Theory]
    [InlineData("backup", "Sauvegarde en échec")]
    [InlineData("verify", "Essai de restauration en échec")]
    public async Task Failure_is_mailed_to_admins_only(string subject, string title)
    {
        await using var host = await PortalHost.StartAsync();
        await host.AdminAsync();
        await host.AddUserAsync("manager@example.test", otp: true, new Grant(Role.StationManager, null));
        await host.RunJobsAsync();
        host.Mail.Sent.Clear();

        Assert.Equal(0, await RunAsync(host, "backup-alert", subject));

        await host.RunJobsAsync();
        var mail = Assert.Single(host.Mail.Sent);
        Assert.Equal("admin@example.test", mail.To);
        Assert.Contains(title, mail.Subject, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unknown_arguments_change_nothing()
    {
        await using var host = await PortalHost.StartAsync();
        Assert.Equal(2, await RunAsync(host, "backup-alert"));
        Assert.Equal(2, await RunAsync(host, "backup-alert", "autre"));
        Assert.Equal(2, await RunAsync(host, "after-restore", "--force"));
    }

    private static Task<int> RunAsync(PortalHost host, params string[] arguments) =>
        MaintenanceCommands.RunAsync(host.Services, arguments, TextWriter.Null, Token);

    public class FakeAzuraCast : DispatchProxy
    {
        public bool Live { get; set; }

        public string? Error { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod!.Name != nameof(IAzuraCastClient.GetNowPlayingAsync)
                ? throw new NotSupportedException(targetMethod.Name)
                : Error is null
                    ? Task.FromResult(JsonSerializer.Deserialize<NowPlaying>(
                        $$$"""{"is_online":true,"live":{"is_live":{{{(Live ? "true" : "false")}}}},"listeners":{"current":0}}""",
                        new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })!)
                    : Task.FromException<NowPlaying>(new AzuraCastException(Error, "Hors ligne."));
    }
}
