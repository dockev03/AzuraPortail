using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Segments;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AzuraPortail.Api.Tests;

/// <summary>Grille (GRI-01, GRI-02) : brouillon, publication, versions, droits et export. On est mercredi 10 juin 2026.</summary>
public sealed class ScheduleTests
{
    private static readonly string[] _days =
        ["monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday"];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Draft_belongs_to_managers_of_the_whole_station()
    {
        await using var host = await PortalHost.StartAsync();
        var show = await host.AddShowAsync("Matinale");
        await host.AddUserAsync("animateur@example.test", otp: false, new Grant(Role.Host, null));
        await host.AddUserAsync("partiel@example.test", otp: true, new Grant(Role.StationManager, show));
        var id = Guid.NewGuid();
        (string Method, string Path)[] routes =
        [
            ("GET", "/api/schedule/draft"), ("PUT", "/api/schedule/draft"), ("GET", "/api/schedule/draft/preview"),
            ("POST", "/api/schedule/draft/discard"), ("POST", "/api/schedule/draft/publish"),
            ("GET", "/api/schedule/versions"), ("POST", $"/api/schedule/versions/{id}/restore"),
        ];

        foreach (var email in new[] { "animateur@example.test", "partiel@example.test" })
        {
            var client = await host.SignInAsync(email);
            foreach (var (method, path) in routes)
            {
                var response = await client.SendAsync(
                    new HttpMethod(method), path, method == "GET" ? null : new { });
                Assert.Equal((path, HttpStatusCode.Forbidden), (path, response.StatusCode));
            }

            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/schedule")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client().GetAsync("/api/schedule")).StatusCode);
    }

    [Fact]
    public async Task Draft_stays_invisible_until_published_and_versions_can_come_back()
    {
        await using var host = await PortalHost.StartAsync();
        var show = await host.AddShowAsync("Matinale");
        var manager = await ManagerAsync(host);
        var reader = host.Client();
        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync("/api/public/schedule")).StatusCode);
        var week = Week(show);

        var draft = await SaveAsync(manager, await DraftAsync(manager), week);

        Assert.True(draft.GetProperty("isDraft").GetBoolean());
        Assert.Empty(draft.GetProperty("issues").EnumerateArray());
        Assert.Empty((await manager.JsonAsync("/api/schedule")).GetProperty("slots").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync("/api/public/schedule")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await PublishAsync(manager, draft)).StatusCode);
        Assert.Equal("schedule_no_draft", await PortalClient.CodeAsync(
            await PublishAsync(manager, await DraftAsync(manager))));

        var published = await manager.JsonAsync("/api/schedule");
        Assert.Equal((1, 7), (published.GetProperty("number").GetInt32(), published.GetProperty("slots").GetArrayLength()));

        // Un second brouillon ne change ni la grille publiée ni l'export.
        draft = await SaveAsync(manager, await DraftAsync(manager), week[..6]);
        Assert.Equal(7, (await reader.JsonAsync("/api/public/schedule")).GetProperty("week").GetArrayLength());
        Assert.Equal("schedule_gaps", await PortalClient.CodeAsync(await PublishAsync(manager, draft)));
        Assert.Equal(HttpStatusCode.NoContent, (await PublishAsync(manager, draft, confirmGaps: true)).StatusCode);
        Assert.Equal(6, (await reader.JsonAsync("/api/public/schedule")).GetProperty("week").GetArrayLength());

        var versions = await manager.JsonAsync("/api/schedule/versions");
        Assert.Equal([2, 1], versions.EnumerateArray().Select(v => v.GetProperty("number").GetInt32()));
        var current = await DraftAsync(manager);
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PostAsync(
            $"/api/schedule/versions/{versions[1].GetProperty("id").GetGuid()}/restore", TokenOf(current))).StatusCode);
        draft = await DraftAsync(manager);
        Assert.Equal((true, 7), (draft.GetProperty("isDraft").GetBoolean(), draft.GetProperty("slots").GetArrayLength()));
        Assert.Equal(HttpStatusCode.NoContent, (await PublishAsync(manager, draft)).StatusCode);
        Assert.Equal(3, (await manager.JsonAsync("/api/schedule")).GetProperty("number").GetInt32());

        await host.WithDbAsync(async db => Assert.Equal(3, await db.AuditEntries.CountAsync(
            a => a.Action == "schedule.published" && a.ActorId != null, Token)));
    }

    [Fact]
    public async Task Overlaps_orphans_and_inactive_shows_block_publication()
    {
        await using var host = await PortalHost.StartAsync();
        var show = await host.AddShowAsync("Matinale");
        var manager = await ManagerAsync(host);
        var week = Week(show);
        var extra = Slot("monday", "08:00:00", 60, "live", show);

        var draft = await SaveAsync(manager, await DraftAsync(manager), [.. week, extra]);
        Assert.Equal("schedule_overlap",
            await PortalClient.CodeAsync(await PublishAsync(manager, draft, confirmGaps: true)));

        var orphan = new { key = Guid.NewGuid(), date = "2026-06-15", action = "cancel", slotKey = Guid.NewGuid() };
        draft = await SaveAsync(manager, draft, week, orphan);
        Assert.Equal("schedule_orphan",
            await PortalClient.CodeAsync(await PublishAsync(manager, draft, confirmGaps: true)));

        draft = await SaveAsync(manager, draft, week);
        await host.WithDbAsync(db => db.Shows.ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, false), Token));
        Assert.Equal("schedule_show_inactive", await PortalClient.CodeAsync(await PublishAsync(manager, draft)));
    }

    [Fact]
    public async Task Stale_editor_never_overwrites_someone_else()
    {
        await using var host = await PortalHost.StartAsync();
        var show = await host.AddShowAsync("Matinale");
        var manager = await ManagerAsync(host);
        var stale = await DraftAsync(manager);
        var draft = await SaveAsync(manager, stale, Week(show));

        foreach (var response in new[]
        {
            await PutAsync(manager, stale, []),
            await PublishAsync(manager, stale),
            await manager.PostAsync("/api/schedule/draft/discard", TokenOf(stale)),
        })
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("schedule_changed", await PortalClient.CodeAsync(response));
        }

        // Deux enregistrements au même instant : un seul passe.
        var both = await Task.WhenAll(PutAsync(manager, draft, []), PutAsync(manager, draft, []));
        Assert.Equal(
            [HttpStatusCode.OK, HttpStatusCode.Conflict], both.Select(r => r.StatusCode).Order());

        Assert.Equal(HttpStatusCode.NoContent, (await manager.PostAsync(
            "/api/schedule/draft/discard", TokenOf(await DraftAsync(manager)))).StatusCode);
        Assert.False((await DraftAsync(manager)).GetProperty("isDraft").GetBoolean());
    }

    [Fact]
    public async Task Only_programs_enter_the_schedule()
    {
        await using var host = await PortalHost.StartAsync();
        var show = await host.AddShowAsync("Météo");
        await host.WithDbAsync(db => db.Shows.ExecuteUpdateAsync(
            s => s.SetProperty(x => x.Kind, ShowKind.Segment), Token));
        var manager = await ManagerAsync(host);
        var draft = await DraftAsync(manager);

        foreach (var id in new[] { show, Guid.NewGuid() })
        {
            var refused = await PutAsync(manager, draft, [Slot("monday", "08:00:00", 60, "live", id)]);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal("schedule_invalid", await PortalClient.CodeAsync(refused));
        }
    }

    [Fact]
    public async Task Preview_lists_the_segments_whose_show_changes_and_moves_none()
    {
        await using var host = await PortalHost.StartAsync();
        var (morning, guest) = (await host.AddShowAsync("Matinale"), await host.AddShowAsync("Invité"));
        var weather = await host.AddShowAsync("Météo");
        var manager = await ManagerAsync(host);
        var author = await host.AddUserAsync("auteur@example.test", otp: false, new Grant(Role.Contributor, weather));
        await manager.PostAsync(
            $"/api/shows/{weather}/slots", new { days = new[] { "monday", "friday" }, time = "07:30:00" });
        var due = new DateTimeOffset(2026, 6, 12, 5, 30, 0, TimeSpan.Zero); // Vendredi 7h30 à Paris.
        await AddSegmentAsync(host, weather, author, due);
        var week = Week(morning);
        await PublishAsync(manager, await SaveAsync(manager, await DraftAsync(manager), week));

        // Lundi change pour toujours, vendredi 12 juin par exception.
        var friday = week[4].GetProperty("key").GetGuid();
        week[0] = Slot("monday", "00:00:00", 1440, "recorded", guest, week[0].GetProperty("key").GetGuid());
        await SaveAsync(
            manager, await DraftAsync(manager), week,
            new { key = Guid.NewGuid(), date = "2026-06-12", action = "cancel", slotKey = friday });
        var preview = await manager.JsonAsync("/api/schedule/draft/preview");

        Assert.Equal(1, preview.GetProperty("slots").GetArrayLength());
        Assert.Equal(1, preview.GetProperty("exceptions").GetArrayLength());
        var impacts = preview.GetProperty("impacts").EnumerateArray().ToList();
        Assert.Equal(3, impacts.Count);
        Assert.Equal(("Bulletin", "2026-06-12", "07:30:00", JsonValueKind.Null),
            (impacts[0].GetProperty("title").GetString(), impacts[0].GetProperty("date").GetString(),
                impacts[0].GetProperty("time").GetString(), impacts[0].GetProperty("after").ValueKind));
        Assert.Equal(("monday", guest),
            (impacts[1].GetProperty("day").GetString(), impacts[1].GetProperty("after").GetProperty("showId").GetGuid()));
        Assert.Equal("2026-06-12", impacts[2].GetProperty("date").GetString());

        await PublishAsync(manager, await DraftAsync(manager), confirmGaps: true);
        await host.WithDbAsync(async db => Assert.Equal(due, (await db.Segments.SingleAsync(Token)).DueAt));
    }

    [Fact]
    public async Task Public_export_gives_resolved_days_without_any_person()
    {
        await using var host = await PortalHost.StartAsync();
        var show = await host.AddShowAsync("Matinale");
        var manager = await ManagerAsync(host);
        var week = Week(show);
        var add = new
        {
            key = Guid.NewGuid(),
            date = "2026-06-12",
            action = "replace",
            slotKey = week[4].GetProperty("key").GetGuid(),
            time = "00:00:00",
            durationMinutes = 1440,
            kind = "music",
        };
        await PublishAsync(manager, await SaveAsync(manager, await DraftAsync(manager), week, add));

        var response = await host.Client().GetAsync("/api/public/schedule");

        Assert.Equal("*", Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
        Assert.NotNull(response.Headers.ETag);
        var text = await response.Content.ReadAsStringAsync(Token);
        Assert.DoesNotContain("resp", text, StringComparison.OrdinalIgnoreCase);
        var export = JsonDocument.Parse(text).RootElement;
        Assert.Equal(
            ["publishedAt", "station", "timeZone", "upcoming", "version", "week"],
            export.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        var upcoming = export.GetProperty("upcoming");
        Assert.Equal(14, upcoming.GetArrayLength());
        Assert.Equal(("2026-06-10T00:00:00+02:00", "Matinale"),
            (upcoming[0].GetProperty("start").GetString(), upcoming[0].GetProperty("show").GetString()));
        Assert.Equal(("music", JsonValueKind.Null),
            (upcoming[2].GetProperty("kind").GetString(), upcoming[2].GetProperty("show").ValueKind));
    }

    private static async Task<PortalClient> ManagerAsync(PortalHost host)
    {
        await host.AddUserAsync("resp@example.test", otp: true, new Grant(Role.StationManager, null));
        return await host.SignInAsync("resp@example.test");
    }

    /// <summary>Une émission par jour, de minuit à minuit.</summary>
    private static JsonElement[] Week(Guid show) =>
        [.. _days.Select(day => Slot(day, "00:00:00", 1440, "live", show))];

    private static JsonElement Slot(
        string day, string time, int durationMinutes, string kind, Guid showId, Guid? key = null) =>
        JsonSerializer.SerializeToElement(
            new { key = key ?? Guid.NewGuid(), day, time, durationMinutes, kind, showId });

    private static Task<JsonElement> DraftAsync(PortalClient client) => client.JsonAsync("/api/schedule/draft");

    private static object TokenOf(JsonElement draft) => new
    {
        versionId = draft.GetProperty("versionId"),
        revision = draft.GetProperty("revision"),
    };

    private static Task<HttpResponseMessage> PutAsync(
        PortalClient client, JsonElement draft, JsonElement[] slots, params object[] exceptions) =>
        client.PutAsync("/api/schedule/draft", new
        {
            versionId = draft.GetProperty("versionId"),
            revision = draft.GetProperty("revision"),
            slots,
            exceptions,
        });

    private static async Task<JsonElement> SaveAsync(
        PortalClient client, JsonElement draft, JsonElement[] slots, params object[] exceptions)
    {
        var response = await PutAsync(client, draft, slots, exceptions);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Token);
    }

    private static Task<HttpResponseMessage> PublishAsync(
        PortalClient client, JsonElement draft, bool confirmGaps = false) =>
        client.PostAsync("/api/schedule/draft/publish", new
        {
            versionId = draft.GetProperty("versionId"),
            revision = draft.GetProperty("revision"),
            confirmGaps,
        });

    private static Task AddSegmentAsync(PortalHost host, Guid show, Guid author, DateTimeOffset due) =>
        host.WithDbAsync(async db =>
        {
            var station = await db.Stations.Select(s => s.Id).SingleAsync(Token);
            var sound = new AudioAsset
            {
                StationId = station,
                OwnerId = author,
                ShowId = show,
                Kind = AudioKind.Segment,
                Title = "Bulletin",
                Status = AudioStatus.Ready,
            };
            db.AudioAssets.Add(sound);
            db.Segments.Add(new Segment
            {
                StationId = station,
                ShowId = show,
                AuthorId = author,
                SubmittedById = author,
                AudioAssetId = sound.Id,
                Title = "Bulletin",
                DueAt = due,
                WindowEnd = due.AddMinutes(15),
                Mode = "soft",
            });
            await db.SaveChangesAsync(Token);
        });
}
