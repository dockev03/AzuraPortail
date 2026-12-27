using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Plays;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Reports;
using AzuraPortail.StudioSimulator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Api.Tests;

/// <summary>Rapport d'émission (PIL-05). Mercredi 10 juin 2026 : 7h à Paris = 5h UTC.</summary>
public sealed class ShowReportTests
{
    private static readonly DateTimeOffset _seven = new(2026, 6, 10, 5, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset _eight = _seven.AddHours(1);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_report_is_sent_once_to_the_hosts_of_the_show_and_says_what_is_missing()
    {
        await using var host = await PortalHost.StartAsync();
        var show = await host.AddShowAsync("Matinale");
        var other = await host.AddShowAsync("Autre");
        var manager = await host.AddUserAsync("resp@example.test", otp: true, new Grant(Role.StationManager, null));
        await host.AddUserAsync("anim@example.test", otp: false, new Grant(Role.Host, show));
        await host.AddUserAsync("voisin@example.test", otp: false, new Grant(Role.Host, other));
        await host.AddUserAsync("tous@example.test", otp: false, new Grant(Role.Host, null));
        await PublishAsync(host, manager, DayOfWeek.Wednesday, new(7, 0), show);
        await CursorAsync(host, "azuracast", _eight.AddMinutes(1));
        host.Mail.Sent.Clear();

        // Le studio n'a rien renvoyé : le rapport attend.
        await RunAsync(host, _eight.AddMinutes(5));
        Assert.Empty(host.Mail.Sent);

        await RunAsync(host, _eight.AddHours(2));
        await RunAsync(host, _eight.AddHours(2).AddMinutes(1));

        var mail = Assert.Single(host.Mail.Sent);
        Assert.Equal("anim@example.test", mail.To);
        Assert.Contains("Matinale", mail.Subject, StringComparison.Ordinal);
        Assert.Contains("manquaient", mail.Text, StringComparison.Ordinal);
        Assert.Equal("rapport-2026-06-10-0700.pdf", mail.Attachment!.FileName);
        var pdf = Encoding.Latin1.GetString(mail.Attachment.Data);
        Assert.Contains("Le studio n\u0092a pas tout renvoy", pdf, StringComparison.Ordinal);
        Assert.Contains("Micro ouvert : non disponible", pdf, StringComparison.Ordinal);
        Assert.Contains("Auditeurs : non disponible", pdf, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_complete_report_carries_titles_markers_and_incidents()
    {
        await using var host = await PortalHost.StartAsync();
        var show = await host.AddShowAsync("Matinale");
        var author = await host.AddUserAsync("anim@example.test", otp: false, new Grant(Role.Host, show));
        await PublishAsync(host, author, DayOfWeek.Wednesday, new(7, 0), show);
        await host.WithDbAsync(async db =>
        {
            var station = await db.Stations.Select(s => s.Id).SingleAsync(Token);
            db.Plays.Add(new()
            {
                StationId = station,
                EventId = "studio-1",
                Origin = PlayOrigin.Studio,
                StartedAt = _seven.AddMinutes(1),
                EndedAt = _seven.AddMinutes(4),
                Title = "Chanson",
                Artist = "Groupe",
            });
            db.AirEvents.Add(new()
            {
                StationId = station,
                EventId = Guid.NewGuid(),
                Type = AirEventType.Marker,
                At = _seven.AddMinutes(10),
                Label = "Fou rire",
                DeviceName = "Studio",
            });
            db.ArchiveGaps.Add(new()
            {
                StationId = station,
                StartedAt = _seven.AddMinutes(20),
                EndedAt = _seven.AddMinutes(21),
                Cause = "fallback",
            });
            db.LiveSessions.Add(new()
            {
                StationId = station,
                StartedAt = _seven,
                EndedAt = _eight,
                Source = LiveSource.Studio,
            });
            db.StudioSpans.Add(new() { StationId = station, StartedAt = _seven, EndedAt = _seven.AddMinutes(12), MicOpen = true });
            db.StudioSpans.Add(new() { StationId = station, StartedAt = _seven.AddMinutes(12), EndedAt = _eight, MicOpen = false });
            db.ListenerSamples.AddRange(Enumerable.Range(0, 120).Select(i => new ListenerSample
            {
                StationId = station,
                At = _seven.AddSeconds(30 * i),
                Listeners = 4,
                IsLive = true,
                IsRecorderListening = true,
            }));
            await db.SaveChangesAsync(Token);
        });
        await CursorAsync(host, "azuracast", _eight);
        await CursorAsync(host, "studio", _eight);
        host.Mail.Sent.Clear();

        await RunAsync(host, _eight.AddMinutes(5));

        var mail = Assert.Single(host.Mail.Sent);
        Assert.DoesNotContain("manquaient", mail.Text, StringComparison.Ordinal);
        var pdf = Encoding.Latin1.GetString(mail.Attachment!.Data);
        foreach (var expected in new[]
        {
            "Rien : toutes les donn", "Chanson", "Groupe", "Fou rire", "Message de repli",
            "Micro ouvert : 00:12:00", "3 en moyenne, 3 au maximum",
        })
        {
            Assert.Contains(expected, pdf, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_host_only_lists_and_downloads_the_reports_of_their_show()
    {
        await using var host = await PortalHost.StartAsync();
        var mine = await host.AddShowAsync("Matinale");
        var other = await host.AddShowAsync("Autre");
        var manager = await host.AddUserAsync("resp@example.test", otp: true, new Grant(Role.StationManager, null));
        await host.AddUserAsync("anim@example.test", otp: false, new Grant(Role.Host, mine));
        await host.AddUserAsync("vente@example.test", otp: false, new Grant(Role.Sales, null));
        var key = await PublishAsync(host, manager, DayOfWeek.Wednesday, new(7, 0), mine);
        var otherKey = await PublishAsync(host, manager, DayOfWeek.Wednesday, new(8, 0), other, key);
        var animator = await host.SignInAsync("anim@example.test");

        var list = await animator.JsonAsync("/api/reports?from=2026-06-10&to=2026-06-10");

        var item = Assert.Single(list.GetProperty("items").EnumerateArray());
        Assert.Equal("Matinale", item.GetProperty("show").GetString());
        var pdf = await animator.GetAsync($"/api/reports/2026-06-10/{key}/pdf");
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType!.MediaType);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await animator.GetAsync($"/api/reports/2026-06-10/{otherKey}/pdf")).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound, (await animator.GetAsync($"/api/reports/2026-06-11/{key}/pdf")).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await animator.GetAsync("/api/reports?from=2026-01-01&to=2026-06-10")).StatusCode);
        var sales = await host.SignInAsync("vente@example.test");
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.GetAsync("/api/reports")).StatusCode);
    }

    [Fact]
    public async Task A_show_over_the_autumn_clock_change_lasts_its_real_time()
    {
        await using var host = await PortalHost.StartAsync();
        var show = await host.AddShowAsync("Nuit");
        var manager = await host.AddUserAsync("resp@example.test", otp: true, new Grant(Role.StationManager, null));
        await PublishAsync(host, manager, DayOfWeek.Sunday, new(1, 30), show);
        host.Time.Now = new(2026, 10, 25, 12, 0, 0, TimeSpan.Zero);
        var client = await host.SignInAsync("resp@example.test");

        var list = await client.JsonAsync("/api/reports?from=2026-10-25&to=2026-10-25");

        // 01:30 été + 90 minutes d'horloge locale : 03:00 hiver, soit 2 h 30 réelles.
        var item = Assert.Single(list.GetProperty("items").EnumerateArray());
        Assert.Equal("2026-10-25T01:30:00+02:00", item.GetProperty("start").GetString());
        Assert.Equal("2026-10-25T03:00:00+01:00", item.GetProperty("end").GetString());
    }

    [Fact]
    public async Task Studio_states_build_the_microphone_periods()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        var created = await admin.PostAsync("/api/devices", new { name = "Studio", kind = "antenna_live" });
        var code = (await created.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("code").GetString()!;
        var http = host.Server.CreateClient();
        var pairing = await new StudioClient(host.Server.CreateClient()).PairAsync(code, "1", Token);
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pairing.Token);
        var start = host.Time.Now;

        await StateAsync(0, live: true, mic: false);
        await StateAsync(15, live: true, mic: true);
        await StateAsync(30, live: true, mic: true);
        await StateAsync(40, live: true, mic: false);
        // Cinq minutes sans nouvelle : rien n'est supposé entre les deux.
        await StateAsync(340, live: true, mic: true);
        await StateAsync(350, live: false, mic: false);

        await host.WithDbAsync(async db =>
        {
            var spans = await db.StudioSpans.OrderBy(s => s.StartedAt).ToListAsync(Token);
            Assert.Equal(
                [(0d, 15d, false), (15d, 40d, true), (40d, 40d, false), (340d, 350d, true)],
                spans.Select(s => (
                    (s.StartedAt - start).TotalSeconds, (s.EndedAt - start).TotalSeconds, s.MicOpen)));
        });

        async Task StateAsync(int second, bool live, bool mic)
        {
            host.Time.Now = start.AddSeconds(second);
            var response = await http.PutAsJsonAsync(
                "/api/studio/v1/state",
                new { live, micOpen = mic, planRevision = 0, missingMedia = 0, pendingPlays = 0 },
                Token);
            Assert.True(response.IsSuccessStatusCode, response.StatusCode.ToString());
        }
    }

    private static async Task RunAsync(PortalHost host, DateTimeOffset now)
    {
        host.Time.Now = now;
        await using (var scope = host.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredKeyedService<IJobHandler>(SendShowReports.Type)
                .HandleAsync(new Job { Type = SendShowReports.Type, Payload = "{}" }, Token);
        }

        await host.RunJobsAsync();
    }

    private static Task CursorAsync(PortalHost host, string source, DateTimeOffset at) =>
        host.WithDbAsync(async db =>
        {
            db.PlayCursors.Add(new()
            {
                StationId = await db.Stations.Select(s => s.Id).SingleAsync(Token),
                Source = source,
                LastSuccessAt = at,
            });
            await db.SaveChangesAsync(Token);
        });

    /// <summary>Ajoute un créneau en direct à la grille publiée, et rend sa clé.</summary>
    private static async Task<Guid> PublishAsync(
        PortalHost host, Guid author, DayOfWeek day, TimeOnly time, Guid show, Guid? after = null)
    {
        var key = Guid.CreateVersion7();
        await host.WithDbAsync(async db =>
        {
            var station = await db.Stations.Select(s => s.Id).SingleAsync(Token);
            var version = after is null
                ? new ScheduleVersion
                {
                    StationId = station,
                    AuthorId = author,
                    Status = ScheduleStatus.Published,
                    Number = 1,
                    PublishedAt = _seven.AddDays(-30),
                }
                : await db.ScheduleVersions.SingleAsync(Token);
            var slot = new TemplateSlot
            {
                VersionId = version.Id,
                StationId = station,
                Key = key,
                Day = day,
                Time = time,
                DurationMinutes = day == DayOfWeek.Sunday ? 90 : 60,
                Kind = ScheduleKind.Live,
                ShowId = show,
            };
            if (after is null)
            {
                version.Slots.Add(slot);
                db.ScheduleVersions.Add(version);
            }
            else
            {
                db.Add(slot);
            }

            await db.SaveChangesAsync(Token);
        });
        return key;
    }
}
