using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Mail;
using AzuraPortail.Infrastructure.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Api.Tests;

public sealed class NotificationTests
{
    private const string Email = "nouveau@example.test";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Invitation_is_mailed_and_its_link_is_unreadable_in_the_queue()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        await host.RunJobsAsync();
        host.Mail.Sent.Clear();

        var link = await LinkAsync(await InviteAsync(admin));
        var token = link.Split('#')[1];

        Assert.Empty(host.Mail.Sent);
        await host.WithDbAsync(async db =>
        {
            var payloads = await db.Jobs.AsNoTracking().Select(j => j.Payload).ToListAsync(Token);
            Assert.All(payloads, payload =>
            {
                Assert.DoesNotContain(token, payload, StringComparison.Ordinal);
                Assert.DoesNotContain(Email, payload, StringComparison.Ordinal);
            });
        });

        await host.RunJobsAsync();

        var mail = Assert.Single(host.Mail.Sent);
        Assert.Equal((Email, "Nouveau", "Test"), (mail.To, mail.ToName, mail.FromName));
        Assert.Equal("Votre accès au portail Test", mail.Subject);
        Assert.Contains(link, mail.Text, StringComparison.Ordinal);
        // 48 h après le 10 juin 14 h à Paris.
        Assert.Contains("12/06/2026 14:00 (+02:00)", mail.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Smtp_outage_blocks_nothing_and_is_retried_later()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        await host.RunJobsAsync();
        host.Mail.Sent.Clear();
        host.Mail.Down = true;

        Assert.Equal(HttpStatusCode.Created, (await InviteAsync(admin)).StatusCode);
        await host.RunJobsAsync();
        host.Time.Now += JobQueue.RetryDelay(1);
        await host.RunJobsAsync();

        await host.WithDbAsync(async db =>
        {
            var job = await db.Jobs.AsNoTracking().SingleAsync(j => j.Status == JobStatus.Pending, Token);
            Assert.Equal((2, MailQueue.MaxAttempts), (job.Attempts, job.MaxAttempts));
        });

        host.Mail.Down = false;
        host.Time.Now += JobQueue.RetryDelay(2);
        await host.RunJobsAsync();
        Assert.Single(host.Mail.Sent);
    }

    [Fact]
    public async Task Invitation_that_expired_in_the_queue_is_not_sent()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        await host.RunJobsAsync();
        host.Mail.Sent.Clear();
        await InviteAsync(admin);

        host.Time.Now += TimeSpan.FromHours(48);
        await host.RunJobsAsync();

        Assert.Empty(host.Mail.Sent);
    }

    [Fact]
    public async Task Privileged_login_from_a_new_device_raises_one_alert()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();

        // Même navigateur : reconnu.
        Assert.Equal(HttpStatusCode.NoContent,
            (await admin.LoginAsync("admin@example.test", PortalHost.Password)).StatusCode);
        await host.RunJobsAsync();
        var mail = Assert.Single(Alerts(host));
        Assert.Equal("Test : Connexion depuis un nouvel appareil", mail.Subject);
        Assert.Contains("10/06/2026 14:00", mail.Text, StringComparison.Ordinal);
        Assert.Contains("https://portail.example/notifications", mail.Text, StringComparison.Ordinal);

        var other = await host.SignInAsync("admin@example.test");
        await host.RunJobsAsync();
        Assert.Equal(2, Alerts(host).Count);
        var list = await other.JsonAsync("/api/notifications");
        Assert.Equal(2, list.GetProperty("unread").GetInt32());
    }

    [Fact]
    public async Task Others_get_no_device_alert()
    {
        await using var host = await PortalHost.StartAsync();
        await host.AddUserAsync(Email, otp: false, new Grant(Role.Contributor, null));

        await host.SignInAsync(Email);
        await host.RunJobsAsync();

        Assert.Empty(Alerts(host));
    }

    [Fact]
    public async Task Forged_device_cookie_is_replaced()
    {
        await using var host = await PortalHost.StartAsync();
        await host.AddUserAsync(Email, otp: false, new Grant(Role.Contributor, null));
        var client = host.Client();
        client.Device = "__Host-portal_device=court";

        await client.LoginAsync(Email, PortalHost.Password);

        Assert.NotEqual("__Host-portal_device=court", client.Device);
    }

    [Fact]
    public async Task Everyone_reads_their_own_notifications_only()
    {
        await using var host = await PortalHost.StartAsync();
        var first = await host.AddUserAsync("a@example.test", otp: false);
        await host.AddUserAsync("b@example.test", otp: false);
        await NotifyAsync(host, first, "1");
        await NotifyAsync(host, first, "2");
        var owner = await host.SignInAsync("a@example.test");
        var other = await host.SignInAsync("b@example.test");

        var list = await owner.JsonAsync("/api/notifications");
        var id = list.GetProperty("items")[0].GetProperty("id").GetGuid();
        Assert.Equal(2, list.GetProperty("unread").GetInt32());
        Assert.StartsWith("Essai ", list.GetProperty("items")[0].GetProperty("title").GetString(), StringComparison.Ordinal);
        Assert.Empty((await other.JsonAsync("/api/notifications")).GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"/api/notifications/{id}/read")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsync($"/api/notifications/{id}/read")).StatusCode);
        Assert.Equal(1, (await owner.JsonAsync("/api/notifications")).GetProperty("unread").GetInt32());
        await other.PostAsync("/api/notifications/read-all");
        Assert.Equal(1, (await owner.JsonAsync("/api/notifications")).GetProperty("unread").GetInt32());
        await owner.PostAsync("/api/notifications/read-all");
        Assert.Equal(0, (await owner.JsonAsync("/api/notifications")).GetProperty("unread").GetInt32());
    }

    [Fact]
    public async Task Digest_groups_what_waited_but_never_delays_security()
    {
        await using var host = await PortalHost.StartAsync();
        var userId = await host.AddUserAsync("admin@example.test", otp: true, new Grant(Role.Admin, null));
        var client = await host.SignInAsync("admin@example.test");
        Assert.False((await client.JsonAsync("/api/notifications/preferences"))
            .GetProperty("emailDigest").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent,
            (await client.PutAsync("/api/notifications/preferences", new { emailDigest = true })).StatusCode);

        foreach (var number in new[] { "1", "2", "3" })
        {
            await NotifyAsync(host, userId, number);
        }

        var lu = (await client.JsonAsync("/api/notifications")).GetProperty("items").EnumerateArray()
            .Single(n => n.GetProperty("title").GetString() == "Essai 3").GetProperty("id").GetGuid();
        await client.PostAsync($"/api/notifications/{lu}/read");
        await host.RunJobsAsync();
        host.Mail.Sent.Clear();

        // Connexion d'un autre appareil : envoyée tout de suite malgré le résumé.
        await host.SignInAsync("admin@example.test");
        await host.RunJobsAsync();
        Assert.Equal("Test : Connexion depuis un nouvel appareil", Assert.Single(host.Mail.Sent).Subject);
        host.Mail.Sent.Clear();

        await DigestAsync(host);
        await DigestAsync(host);
        await host.RunJobsAsync();

        var digest = Assert.Single(host.Mail.Sent);
        Assert.Equal("Test : Votre résumé du jour", digest.Subject);
        Assert.Contains("Essai 1", digest.Text, StringComparison.Ordinal);
        Assert.Contains("Essai 2", digest.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Essai 3", digest.Text, StringComparison.Ordinal);
    }

    /// <summary>Sans les invitations envoyées pendant la préparation.</summary>
    private static List<OutgoingMail> Alerts(PortalHost host) =>
        [.. host.Mail.Sent.Where(m => !m.Subject.StartsWith("Votre accès", StringComparison.Ordinal))];

    private static Task NotifyAsync(PortalHost host, Guid userId, string number) => host.WithDbAsync(async db =>
    {
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId, Token);
        await using var scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<NotificationService>().NotifyAsync(
            user, PortalHost.TestEvent, new Dictionary<string, string> { ["n"] = number }, Token);
    });

    private static async Task DigestAsync(PortalHost host)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetRequiredKeyedService<IJobHandler>(SendDigests.Type);
        await handler.HandleAsync(new Job { Type = SendDigests.Type, Payload = "{}" }, Token);
    }

    private static Task<HttpResponseMessage> InviteAsync(PortalClient admin) =>
        admin.PostAsync("/api/users", new { email = Email, name = "Nouveau", roles = Array.Empty<object>() });

    private static async Task<string> LinkAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("link").GetString()!;
}
