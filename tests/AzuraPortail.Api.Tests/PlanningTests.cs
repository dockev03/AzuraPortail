using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Planning;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Infrastructure.Planning;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Api.Tests;

/// <summary>
/// Planning et studio (GRI-05, GRI-06). On est mercredi 10 juin 2026 à 14h à Paris, « Matinale » passe en direct chaque
/// mercredi de 7h à 9h.
/// </summary>
public sealed class PlanningTests
{
    private const string Next = "2026-06-17";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Replacement_goes_through_the_colleague_then_the_manager_and_opens_that_rundown_only()
    {
        await using var world = await World.StartAsync();
        var candidates = await world.Anim.JsonAsync(
            $"/api/planning/candidates?showId={world.Show}&date={Next}&slotKey={world.Key}");
        Assert.Contains(candidates.EnumerateArray(), c => c.GetProperty("id").GetGuid() == world.OtherId);
        Assert.DoesNotContain(candidates.EnumerateArray(), c => c.GetProperty("id").GetGuid() == world.AnimId);

        await world.ProposeAsync();
        Assert.Equal(PlanningErrors.Exists, await PortalClient.CodeAsync(await world.RequestAsync(world.Anim)));
        var rundown = $"/api/rundowns/{Next}/{world.Key}";
        Assert.Equal(HttpStatusCode.NotFound, (await world.Other.GetAsync(rundown)).StatusCode);

        var id = await world.IdAsync(world.Other, "requests");

        // Seul le collègue sollicité répond, et le responsable attend sa réponse.
        Assert.Equal(HttpStatusCode.NotFound,
            (await world.Anim.PostAsync($"/api/planning/replacements/{id}/answer", new { accept = true })).StatusCode);
        Assert.Equal(PlanningErrors.State, await PortalClient.CodeAsync(
            await world.Manager.PostAsync($"/api/planning/replacements/{id}/decision", new { approve = true })));
        Assert.Equal(HttpStatusCode.NoContent,
            (await world.Other.PostAsync($"/api/planning/replacements/{id}/answer", new { accept = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await world.Anim.PostAsync($"/api/planning/replacements/{id}/decision", new { approve = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await world.Other.GetAsync(rundown)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await world.Manager.PostAsync($"/api/planning/replacements/{id}/decision", new { approve = true }))
                .StatusCode);

        Assert.True((await world.Other.JsonAsync(rundown)).GetProperty("canWrite").GetBoolean());
        var added = await world.Other.PostAsync(rundown + "/lines", new { line = new { type = "mic", label = "Ici" } });
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        var line = (await added.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent,
            (await world.Other.PostAsync($"/api/rundowns/lines/{line}/lock")).StatusCode);
        Assert.Single(
            (await world.Other.JsonAsync("/api/rundowns")).EnumerateArray(),
            listed => listed.GetProperty("canWrite").GetBoolean());

        // La semaine suivante reste fermée.
        Assert.Equal(HttpStatusCode.NotFound,
            (await world.Other.GetAsync($"/api/rundowns/2026-06-24/{world.Key}")).StatusCode);

        // Annulé : le conducteur se referme.
        Assert.Equal(HttpStatusCode.NoContent,
            (await world.Anim.DeleteAsync($"/api/planning/replacements/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await world.Other.GetAsync(rundown)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await world.Other.PostAsync($"/api/rundowns/lines/{line}/lock")).StatusCode);

        await world.Host.WithDbAsync(async db =>
        {
            var types = await db.Notifications.Select(n => n.Type).ToListAsync(Token);
            Assert.Contains("planning.proposed", types);
            Assert.Contains("planning.accepted", types);
            Assert.Contains("planning.approved", types);
            Assert.Contains("planning.cancelled", types);
        });
    }

    [Fact]
    public async Task Manager_does_not_decide_a_replacement_they_take()
    {
        await using var world = await World.StartAsync();
        Assert.Equal(HttpStatusCode.NoContent,
            (await world.RequestAsync(world.Anim, world.ManagerId)).StatusCode);
        var id = await world.IdAsync(world.Manager, "requests");
        await world.Manager.PostAsync($"/api/planning/replacements/{id}/answer", new { accept = true });

        Assert.Equal(PlanningErrors.SelfApproval, await PortalClient.CodeAsync(
            await world.Manager.PostAsync($"/api/planning/replacements/{id}/decision", new { approve = true })));
    }

    [Fact]
    public async Task Absences_show_dates_to_co_hosts_and_managers_only()
    {
        await using var world = await World.StartAsync();
        var co = await world.UserAsync("co@example.test", new Grant(Role.Host, world.Show));
        var reader = await world.UserAsync("chro@example.test", new Grant(Role.Contributor, world.Show));
        var absence = new { from = Next, to = "2026-06-19" };
        Assert.Equal(HttpStatusCode.NoContent,
            (await world.Anim.PostAsync("/api/planning/absences", absence)).StatusCode);
        Assert.Equal(PlanningErrors.AbsenceOverlap, await PortalClient.CodeAsync(
            await world.Anim.PostAsync("/api/planning/absences", absence)));

        var seen = Assert.Single((await co.Client.JsonAsync("/api/planning")).GetProperty("team").EnumerateArray());
        Assert.Equal(["from", "id", "name", "to", "userId"], seen.EnumerateObject().Select(p => p.Name).Order());
        Assert.Empty((await world.Other.JsonAsync("/api/planning")).GetProperty("team").EnumerateArray());
        Assert.Single((await world.Manager.JsonAsync("/api/planning")).GetProperty("team").EnumerateArray());
        Assert.True((await world.Anim.JsonAsync("/api/planning")).GetProperty("shifts").EnumerateArray()
            .Single(s => s.GetProperty("date").GetString() == Next).GetProperty("absent").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.Client.GetAsync("/api/planning")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await world.Host.Client().GetAsync("/api/planning")).StatusCode);

        // Pour autrui : responsable seulement, et personne ne retire l'absence d'un autre.
        var forOther = new { from = Next, to = Next, userId = world.OtherId };
        Assert.Equal(HttpStatusCode.Forbidden,
            (await world.Anim.PostAsync("/api/planning/absences", forOther)).StatusCode);
        var id = seen.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await co.Client.DeleteAsync($"/api/planning/absences/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await world.Manager.PostAsync("/api/planning/absences", forOther)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await world.Manager.DeleteAsync($"/api/planning/absences/{id}")).StatusCode);
        await world.Host.WithDbAsync(async db =>
            Assert.Equal(1, await db.Absences.IgnoreQueryFilters().CountAsync(Token)));
    }

    [Fact]
    public async Task Publication_asks_to_accept_a_new_time_and_lapses_a_removed_shift()
    {
        await using var world = await World.StartAsync();
        await world.ProposeAsync();
        var id = await world.IdAsync(world.Other, "requests");
        await world.Other.PostAsync($"/api/planning/replacements/{id}/answer", new { accept = true });
        await world.Manager.PostAsync($"/api/planning/replacements/{id}/decision", new { approve = true });

        var preview = await world.PublishAsync(world.Slot(new(8, 0)));
        Assert.Single(preview.GetProperty("replacements").EnumerateArray());
        Assert.Equal(ReplacementStatus.Proposed, await world.StatusAsync());

        preview = await world.PublishAsync();
        Assert.Single(preview.GetProperty("replacements").EnumerateArray());
        Assert.Equal(ReplacementStatus.Lapsed, await world.StatusAsync());
    }

    [Fact]
    public async Task Unanswered_request_is_reminded_then_expires()
    {
        await using var world = await World.StartAsync();
        await world.ProposeAsync();

        world.Host.Time.Now = new(2026, 6, 15, 6, 0, 0, TimeSpan.Zero);
        await world.WatchAsync();
        await world.WatchAsync();
        await world.Host.WithDbAsync(async db => Assert.Equal(
            2, await db.Notifications.CountAsync(n => n.Type == "planning.reminder", Token)));

        world.Host.Time.Now = new(2026, 6, 17, 5, 0, 0, TimeSpan.Zero);
        await world.WatchAsync();
        Assert.Equal(ReplacementStatus.Expired, await world.StatusAsync());
    }

    [Fact]
    public async Task Request_lapses_when_the_host_loses_the_show()
    {
        await using var world = await World.StartAsync();
        await world.ProposeAsync();
        await world.Host.WithDbAsync(db =>
            db.RoleGrants.Where(g => g.UserId == world.AnimId).ExecuteDeleteAsync(Token));

        await world.WatchAsync();

        Assert.Equal(ReplacementStatus.Lapsed, await world.StatusAsync());
    }

    [Fact]
    public async Task Two_simultaneous_bookings_of_a_slot_leave_only_one()
    {
        await using var world = await World.StartAsync();
        var booking = new { date = Next, from = "14:00", to = "15:00", reason = "Essai" };

        var answers = await Task.WhenAll(
            world.Anim.PostAsync("/api/studio-bookings", booking),
            world.Other.PostAsync("/api/studio-bookings", booking));

        Assert.Single(answers, a => a.StatusCode == HttpStatusCode.NoContent);
        var refused = Assert.Single(answers, a => a.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(PlanningErrors.BookingOverlap, await PortalClient.CodeAsync(refused));

        // Bout à bout : accepté.
        Assert.Equal(HttpStatusCode.NoContent, (await world.Anim.PostAsync(
            "/api/studio-bookings", new { date = Next, from = "15:00", to = "16:00", reason = "Suite" })).StatusCode);
    }

    [Fact]
    public async Task Booking_rights_live_priority_and_cancellation()
    {
        await using var world = await World.StartAsync();
        var reader = await world.UserAsync("chro@example.test", new Grant(Role.Contributor, world.Show));
        var sales = await world.UserAsync("pub@example.test", new Grant(Role.Sales, null));
        var booking = new { date = Next, from = "14:00", to = "15:00", reason = "Montage" };

        Assert.Equal(PlanningErrors.BookingLive, await PortalClient.CodeAsync(await reader.Client.PostAsync(
            "/api/studio-bookings", new { date = Next, from = "08:00", to = "10:00", reason = "Direct" })));
        Assert.Equal(PlanningErrors.BookingInvalid, await PortalClient.CodeAsync(await reader.Client.PostAsync(
            "/api/studio-bookings", new { date = Next, from = "14:00", to = "15:00", reason = " " })));
        Assert.Equal(HttpStatusCode.Forbidden,
            (await sales.Client.PostAsync("/api/studio-bookings", booking)).StatusCode);
        Assert.False((await sales.Client.JsonAsync("/api/studio-bookings")).GetProperty("canBook").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent,
            (await reader.Client.PostAsync("/api/studio-bookings", booking)).StatusCode);

        var id = (await world.Anim.JsonAsync("/api/studio-bookings")).GetProperty("bookings")[0]
            .GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Forbidden,
            (await world.Anim.DeleteAsync($"/api/studio-bookings/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await world.Manager.DeleteAsync($"/api/studio-bookings/{id}")).StatusCode);

        // Annulée : le créneau se libère.
        Assert.Equal(HttpStatusCode.NoContent,
            (await world.Anim.PostAsync("/api/studio-bookings", booking)).StatusCode);
        await world.Host.WithDbAsync(async db => Assert.Equal(
            1, await db.Notifications.CountAsync(n => n.Type == "booking.cancelled", Token)));
    }

    [Fact]
    public async Task Live_published_afterwards_keeps_the_booking_and_warns_once()
    {
        await using var world = await World.StartAsync();
        await world.Other.PostAsync(
            "/api/studio-bookings", new { date = Next, from = "14:00", to = "15:00", reason = "Essai" });

        var preview = await world.PublishAsync(world.Slot(new(14, 0)));
        await world.WatchAsync();

        Assert.Single(preview.GetProperty("bookings").EnumerateArray());
        var kept = Assert.Single(
            (await world.Other.JsonAsync("/api/studio-bookings")).GetProperty("bookings").EnumerateArray());
        Assert.True(kept.GetProperty("conflict").GetBoolean());
        await world.Host.WithDbAsync(async db => Assert.Equal(
            2, await db.Notifications.CountAsync(n => n.Type == "booking.conflict", Token)));
    }

    [Fact]
    public async Task Calendar_address_is_secret_personal_and_revocable()
    {
        await using var world = await World.StartAsync();
        await world.Anim.PostAsync("/api/planning/absences", new { from = "2026-06-24", to = "2026-06-24" });
        await world.Other.PostAsync(
            "/api/studio-bookings", new { date = Next, from = "14:00", to = "15:00", reason = "Secret" });
        var first = await world.IssueAsync(world.Anim);
        var anonymous = world.Host.Client();

        var response = await anonymous.GetAsync(first);
        Assert.Equal("text/calendar", response.Content.Headers.ContentType!.MediaType);
        var calendar = await response.Content.ReadAsStringAsync(Token);
        Assert.Contains("SUMMARY:Matinale", calendar, StringComparison.Ordinal);
        Assert.Contains("DTSTART:20260617T050000Z", calendar, StringComparison.Ordinal);
        Assert.Contains("DTSTART;VALUE=DATE:20260624", calendar, StringComparison.Ordinal);
        Assert.DoesNotContain("Secret", calendar, StringComparison.Ordinal);
        await world.Host.WithDbAsync(async db => Assert.DoesNotContain(
            (await db.AuditEntries.ToListAsync(Token)).Select(e => e.ObjectLabel + e.Before + e.After),
            text => text.Contains(first.Split('/')[^1].Replace(".ics", "", StringComparison.Ordinal),
                StringComparison.Ordinal)));

        var second = await world.IssueAsync(world.Anim);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync(first)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync(second)).StatusCode);

        await world.Host.WithDbAsync(db => db.Users.Where(u => u.Id == world.AnimId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.IsActive, false), Token));
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync(second)).StatusCode);

        var third = await world.IssueAsync(world.Other);
        Assert.Equal(HttpStatusCode.NoContent, (await world.Other.DeleteAsync("/api/calendar-feed")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync(third)).StatusCode);
    }

    [Fact]
    public async Task Calendar_follows_an_approved_replacement_and_calls_are_limited()
    {
        await using var world = await World.StartAsync();
        await world.ProposeAsync();
        var id = await world.IdAsync(world.Other, "requests");
        await world.Other.PostAsync($"/api/planning/replacements/{id}/answer", new { accept = true });
        await world.Manager.PostAsync($"/api/planning/replacements/{id}/decision", new { approve = true });
        var anonymous = world.Host.Client();
        var mine = await world.IssueAsync(world.Anim);
        var theirs = await world.IssueAsync(world.Other);

        Assert.DoesNotContain("20260617T050000Z", await (await anonymous.GetAsync(mine)).Content.ReadAsStringAsync(Token),
            StringComparison.Ordinal);
        Assert.Contains("SUMMARY:Matinale (remplacement)",
            await (await anonymous.GetAsync(theirs)).Content.ReadAsStringAsync(Token), StringComparison.Ordinal);

        for (var i = 0; i < 9; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync(mine)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await anonymous.GetAsync(mine)).StatusCode);
    }

    [Fact]
    public async Task Night_purge_erases_what_is_older_than_a_year()
    {
        await using var world = await World.StartAsync();
        await world.Anim.PostAsync("/api/planning/absences", new { from = Next, to = Next });
        await world.ProposeAsync();
        await world.Other.PostAsync(
            "/api/studio-bookings", new { date = Next, from = "14:00", to = "15:00", reason = "Essai" });
        world.Host.Time.Now = new(2027, 7, 1, 3, 0, 0, TimeSpan.Zero);

        await using var scope = world.Host.Services.CreateAsyncScope();
        await ActivatorUtilities.CreateInstance<PurgePlanning>(scope.ServiceProvider).HandleAsync(null!, Token);

        await world.Host.WithDbAsync(async db => Assert.Equal(
            (0, 0, 0),
            (await db.Absences.IgnoreQueryFilters().CountAsync(Token),
                await db.Replacements.IgnoreQueryFilters().CountAsync(Token),
                await db.StudioBookings.IgnoreQueryFilters().CountAsync(Token))));
    }

    private sealed class World : IAsyncDisposable
    {
        private World(PortalHost host) => Host = host;

        public PortalHost Host { get; }

        public Guid Key { get; } = Guid.NewGuid();

        public Guid Show { get; private set; }

        public PortalClient Manager { get; private set; } = null!;

        public PortalClient Anim { get; private set; } = null!;

        /// <summary>Anime une autre émission.</summary>
        public PortalClient Other { get; private set; } = null!;

        public Guid ManagerId { get; private set; }

        public Guid AnimId { get; private set; }

        public Guid OtherId { get; private set; }

        public static async Task<World> StartAsync()
        {
            var world = new World(await PortalHost.StartAsync());
            world.Show = await world.Host.AddShowAsync("Matinale");
            var night = await world.Host.AddShowAsync("Nocturne");
            world.ManagerId = await world.Host.AddUserAsync(
                "resp@example.test", otp: true, new Grant(Role.StationManager, null));
            world.Manager = await world.Host.SignInAsync("resp@example.test");
            (world.Anim, world.AnimId) = await world.UserAsync("anim@example.test", new Grant(Role.Host, world.Show));
            (world.Other, world.OtherId) = await world.UserAsync("nuit@example.test", new Grant(Role.Host, night));
            await world.PublishAsync(world.Slot(new(7, 0)));
            return world;
        }

        public async Task<(PortalClient Client, Guid Id)> UserAsync(string email, Grant grant)
        {
            var id = await Host.AddUserAsync(email, otp: false, grant);
            return (await Host.SignInAsync(email), id);
        }

        public SlotContent Slot(TimeOnly time) =>
            new(Key, DayOfWeek.Wednesday, time, 120, ScheduleKind.Live, Show);

        /// <summary>Publie par les vraies routes et rend l'aperçu.</summary>
        public async Task<JsonElement> PublishAsync(params SlotContent[] slots)
        {
            var draft = await Manager.JsonAsync("/api/schedule/draft");
            var saved = await Manager.PutAsync("/api/schedule/draft", new
            {
                versionId = Version(draft),
                revision = draft.GetProperty("revision").GetInt32(),
                slots = slots.Select(s => new
                {
                    s.Key,
                    day = s.Day.ToString().ToLowerInvariant(),
                    s.Time,
                    s.DurationMinutes,
                    s.Kind,
                    s.ShowId,
                }),
                exceptions = Array.Empty<object>(),
            });
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            var preview = await Manager.JsonAsync("/api/schedule/draft/preview");
            var current = preview.GetProperty("draft");
            Assert.Equal(HttpStatusCode.NoContent, (await Manager.PostAsync("/api/schedule/draft/publish", new
            {
                versionId = Version(current),
                revision = current.GetProperty("revision").GetInt32(),
                confirmGaps = true,
            })).StatusCode);
            return preview;

            static Guid? Version(JsonElement view) =>
                view.GetProperty("versionId").ValueKind == JsonValueKind.Null
                    ? null
                    : view.GetProperty("versionId").GetGuid();
        }

        public Task<HttpResponseMessage> RequestAsync(PortalClient client, Guid? substitute = null) =>
            client.PostAsync("/api/planning/replacements", new
            {
                showId = Show,
                date = Next,
                slotKey = Key,
                substituteId = substitute ?? OtherId,
            });

        public async Task ProposeAsync() =>
            Assert.Equal(HttpStatusCode.NoContent, (await RequestAsync(Anim)).StatusCode);

        public async Task<Guid> IdAsync(PortalClient client, string list) =>
            (await client.JsonAsync("/api/planning")).GetProperty(list)[0].GetProperty("id").GetGuid();

        public async Task<string> StatusAsync()
        {
            var status = string.Empty;
            await Host.WithDbAsync(async db => status = (await db.Replacements.SingleAsync(Token)).Status);
            return status;
        }

        public async Task WatchAsync()
        {
            await using var scope = Host.Services.CreateAsyncScope();
            await ActivatorUtilities.CreateInstance<PlanningWatcher>(scope.ServiceProvider).HandleAsync(null!, Token);
        }

        /// <summary>Chemin de la nouvelle adresse.</summary>
        public async Task<string> IssueAsync(PortalClient client)
        {
            var response = await client.PostAsync("/api/calendar-feed");
            var url = (await response.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("url").GetString()!;
            return new Uri(url).AbsolutePath;
        }

        public ValueTask DisposeAsync() => Host.DisposeAsync();
    }
}
