using System.Net;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Accounts;
using AzuraPortail.Core.Audit;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Jobs;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Api.Tests;

public sealed class AuditTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Account_and_show_changes_are_logged_with_before_and_after()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, adminId) = await host.AdminAsync();
        var show = await host.AddShowAsync("Matinale");
        var userId = await host.AddUserAsync("nouveau@example.test", otp: false);

        await admin.PutAsync($"/api/users/{userId}/roles", new { roles = new[] { new { role = "host", showId = show } } });
        await admin.PutAsync($"/api/users/{userId}", new { name = "Autre nom", isActive = true });
        await admin.PostAsync($"/api/users/{userId}/invitation");
        await admin.DeleteAsync($"/api/users/{userId}/sessions");
        await admin.DeleteAsync($"/api/users/{userId}");
        await admin.PostAsync("/api/shows", new { name = "Nocturne" });
        await admin.PutAsync($"/api/shows/{show}", new { name = "Le 7-9", color = "#FF8F00" });

        var entries = await EntriesAsync(admin);
        var mine = entries.Where(e => e.GetProperty("actorId").ValueKind != JsonValueKind.Null
            && e.GetProperty("actorId").GetGuid() == adminId)
            .Select(Action).Where(action => action != AuditActions.AccountPasswordSet).Reverse();
        Assert.Equal(
            [
                AuditActions.AccountRolesChanged, AuditActions.AccountUpdated, AuditActions.AccountLinkRenewed,
                AuditActions.AccountSessionsRevoked, AuditActions.AccountDeleted, AuditActions.ShowCreated,
                AuditActions.ShowUpdated,
            ],
            mine);

        var roles = entries.Single(e => Action(e) == AuditActions.AccountRolesChanged);
        Assert.Empty(roles.GetProperty("before").GetProperty("roles").EnumerateArray());
        var granted = Assert.Single(roles.GetProperty("after").GetProperty("roles").EnumerateArray());
        Assert.Equal("host", granted.GetProperty("role").GetString());
        Assert.Equal("Matinale", granted.GetProperty("show").GetString());
        var updated = entries.Single(e => Action(e) == AuditActions.ShowUpdated);
        Assert.Equal("Matinale", updated.GetProperty("before").GetProperty("name").GetString());
        Assert.Equal("Le 7-9", updated.GetProperty("after").GetProperty("name").GetString());

        // Le choix du mot de passe est attribué à la personne elle-même.
        Assert.Contains(entries, e => Action(e) == AuditActions.AccountPasswordSet
            && e.GetProperty("actorId").GetGuid() == userId);
    }

    [Fact]
    public async Task Nothing_is_logged_when_nothing_changes_or_is_refused()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, adminId) = await host.AdminAsync();
        var before = (await EntriesAsync(admin)).Count;

        await admin.PutAsync($"/api/users/{adminId}", new { name = "admin", isActive = true });
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"/api/users/{adminId}")).StatusCode);

        Assert.Equal(before, (await EntriesAsync(admin)).Count);
    }

    [Fact]
    public async Task No_secret_reaches_the_log()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        var userId = await host.AddUserAsync("nouveau@example.test", otp: false);
        var renewed = await admin.PostAsync($"/api/users/{userId}/invitation");
        var link = await renewed.Content.ReadAsStringAsync(Token);
        var invitation = link.Split('#')[1].Split('"')[0];

        var csv = await (await admin.GetAsync("/api/audit/export")).Content.ReadAsStringAsync(Token);

        Assert.DoesNotContain(PortalHost.Password, csv, StringComparison.Ordinal);
        Assert.DoesNotContain(invitation, csv, StringComparison.Ordinal);
        Assert.DoesNotContain(
            Base32.Encode(host.Phones["admin@example.test"].Secret), csv, StringComparison.Ordinal);
        Assert.DoesNotContain("argon2", csv, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("hash", csv, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task No_route_writes_the_log()
    {
        await using var factory = new PortalFactory("Host=127.0.0.1;Port=1;Username=nobody");
        var methods = factory.Services.GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(r => r.RoutePattern.RawText!.StartsWith("/api/audit", StringComparison.Ordinal))
            .SelectMany(r => r.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods)
            .Distinct();

        Assert.Equal(["GET"], methods);
    }

    [Theory]
    [InlineData("UPDATE audit_log SET object_label = 'x'")]
    [InlineData("DELETE FROM audit_log")]
    [InlineData("TRUNCATE audit_log")]
    public async Task Database_refuses_to_alter_recent_entries(string sql)
    {
        await using var host = await PortalHost.StartAsync();
        host.Time.Now = DateTimeOffset.UtcNow;
        await host.AdminAsync();

        await host.WithDbAsync(async db =>
        {
            var error = await Assert.ThrowsAsync<Npgsql.PostgresException>(
                () => db.Database.ExecuteSqlRawAsync(sql, Token));
            Assert.Contains("ajout seulement", error.MessageText, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Purge_removes_entries_older_than_12_months_only()
    {
        await using var host = await PortalHost.StartAsync();
        var now = DateTimeOffset.UtcNow;
        await host.WithDbAsync(async db =>
        {
            var station = await db.Stations.Select(s => s.Id).SingleAsync(Token);
            foreach (var (label, at) in new[] { ("ancien", now.AddMonths(-13)), ("récent", now.AddMonths(-11)) })
            {
                db.AuditEntries.Add(new AuditEntry
                {
                    StationId = station,
                    At = at,
                    Action = AuditActions.ShowCreated,
                    ObjectType = "show",
                    ObjectLabel = label,
                });
            }

            await db.SaveChangesAsync(Token);
            host.Time.Now = now;

            await new PurgeAuditLog(db, host.Time).HandleAsync(
                new Job { Type = PurgeAuditLog.Type, Payload = "{}" }, Token);

            Assert.Equal("récent", (await db.AuditEntries.AsNoTracking().SingleAsync(Token)).ObjectLabel);
        });
    }

    [Fact]
    public async Task Filters_use_station_days_and_pages_follow_each_other()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, adminId) = await host.AdminAsync();

        // 23 h 30 UTC le 10 juin : déjà le 11 à Paris.
        host.Time.Now = new DateTimeOffset(2026, 6, 10, 23, 30, 0, TimeSpan.Zero);
        var client = await host.SignInAsync("admin@example.test");
        for (var i = 0; i <= AuditEndpoints.PageSize; i++)
        {
            await client.PostAsync("/api/shows", new { name = $"Émission {i}" });
        }

        var query = $"/api/audit?from=2026-06-11&to=2026-06-11&actorId={adminId}&action=show.created";
        var first = await client.JsonAsync(query);
        var second = await client.JsonAsync($"{query}&cursor={first.GetProperty("next").GetGuid()}");

        Assert.Equal(AuditEndpoints.PageSize, first.GetProperty("entries").GetArrayLength());
        Assert.Equal(1, second.GetProperty("entries").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, second.GetProperty("next").ValueKind);
        Assert.Empty((await client.JsonAsync("/api/audit?to=2026-06-10&action=show.created"))
            .GetProperty("entries").EnumerateArray());
    }

    [Fact]
    public async Task Export_neutralises_spreadsheet_formulas()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        await admin.PostAsync("/api/shows", new { name = "=HYPERLINK(\"http://x\")" });

        var response = await admin.GetAsync("/api/audit/export?action=show.created");
        var csv = await response.Content.ReadAsStringAsync(Token);

        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("\"Date\";\"Auteur\"", csv.TrimStart('\uFEFF'), StringComparison.Ordinal);
        Assert.Contains("\"'=HYPERLINK(\"\"http://x\"\")\"", csv, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Every_action_has_a_label()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();

        var actions = await admin.JsonAsync("/api/audit/actions");

        Assert.Equal(AuditActions.All.Count, actions.GetArrayLength());
        Assert.Equal(
            AuditActions.All.Count,
            typeof(AuditActions).GetFields().Count(field => field.IsLiteral));
    }

    private static string Action(JsonElement entry) => entry.GetProperty("action").GetString()!;

    private static async Task<List<JsonElement>> EntriesAsync(PortalClient admin) =>
        [.. (await admin.JsonAsync("/api/audit")).GetProperty("entries").EnumerateArray()];
}
