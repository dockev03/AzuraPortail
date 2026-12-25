using System.Net;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Archive;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Plays;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Core.Segments;
using AzuraPortail.Infrastructure.Archive;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Api.Tests;

/// <summary>Archive (PIL-04). Mercredi 10 juin 2026 : 7h à Paris = 5h UTC.</summary>
public sealed class ArchiveTests
{
    private const int FrameLength = 417;

    private const double FrameSeconds = 1152 / 44100d;

    private static readonly DateTimeOffset _seven = new(2026, 6, 10, 5, 0, 0, TimeSpan.Zero);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_manager_hears_everything_except_the_gaps()
    {
        await using var host = await PortalHost.StartAsync();
        await WriteAsync(host, 0, 600);
        await WriteAsync(host, 630, 1200);
        await host.AddUserAsync("resp@example.test", otp: true, new Grant(Role.StationManager, null));
        var client = await host.SignInAsync("resp@example.test");

        var sound = await client.GetAsync(Audio(60, 120));

        Assert.Equal(HttpStatusCode.OK, sound.StatusCode);
        Assert.Equal("audio/mpeg", sound.Content.Headers.ContentType!.MediaType);
        Assert.Equal(60, (await sound.Content.ReadAsByteArrayAsync(Token)).Length / FrameLength * FrameSeconds, 0.1);

        var crossing = await client.GetAsync(Audio(590, 640));
        Assert.Equal(HttpStatusCode.Conflict, crossing.StatusCode);
        Assert.Equal(ApiErrors.ArchiveGap, await PortalClient.CodeAsync(crossing));
        Assert.Equal(HttpStatusCode.Conflict, (await client.GetAsync(Audio(1100, 1300))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Audio(120, 60))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Audio(0, 3601))).StatusCode);
    }

    [Fact]
    public async Task An_extract_is_named_in_station_time_and_audited()
    {
        await using var host = await PortalHost.StartAsync();
        await WriteAsync(host, 0, 100);
        await WriteAsync(host, 100.2, 200); // Fichier suivant, sans trou.
        var (client, _) = await host.AdminAsync();

        var extract = await client.GetAsync(Audio(90, 110) + "&download=true");

        Assert.Equal(HttpStatusCode.OK, extract.StatusCode);
        Assert.Equal(
            "archive-2026-06-10_07h01m30+0200.mp3", extract.Content.Headers.ContentDisposition!.FileNameStar);
        Assert.Equal(20, (await extract.Content.ReadAsByteArrayAsync(Token)).Length / FrameLength * FrameSeconds, 0.3);
        await host.WithDbAsync(async db => Assert.Equal(
            1, await db.AuditEntries.CountAsync(e => e.Action == AuditActions.ArchiveExtracted, Token)));
    }

    [Fact]
    public async Task A_host_hears_only_the_shows_of_the_schedule_in_force_that_day()
    {
        await using var host = await PortalHost.StartAsync();
        await WriteAsync(host, -1800, 5400);
        var mine = await host.AddShowAsync("Matinale");
        var other = await host.AddShowAsync("Nocturne");
        var user = await host.AddUserAsync("anim@example.test", otp: false, new Grant(Role.Host, mine));
        await PublishAsync(host, user, _seven.AddDays(-3), mine);
        await PublishAsync(host, user, _seven.AddHours(6), other); // Changée ensuite : le passé ne bouge pas.
        var client = await host.SignInAsync("anim@example.test");

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Audio(0, 3600))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Audio(-60, 60))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Audio(3500, 3700))).StatusCode);

        var day = await client.JsonAsync("/api/archive/days/2026-06-10");
        var window = Assert.Single(day.GetProperty("windows").EnumerateArray());
        Assert.Equal("2026-06-10T06:59:50+02:00", window.GetProperty("start").GetString());
        Assert.Equal("Matinale", day.GetProperty("blocks")[0].GetProperty("show").GetString());
    }

    [Fact]
    public async Task A_contributor_hears_only_what_was_proved_on_air()
    {
        await using var host = await PortalHost.StartAsync();
        await WriteAsync(host, 0, 1200);
        var show = await host.AddShowAsync("Météo");
        var author = await host.AddUserAsync("auteur@example.test", otp: false, new Grant(Role.Contributor, show));
        var colleague = await host.AddUserAsync("autre@example.test", otp: false, new Grant(Role.Contributor, show));
        await AirAsync(host, show, author, "La mienne", 300, aired: true);
        await AirAsync(host, show, author, "Manquée", 600, aired: false);
        await AirAsync(host, show, colleague, "La sienne", 900, aired: true);
        var client = await host.SignInAsync("auteur@example.test");

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Audio(300, 330))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Audio(600, 630))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Audio(900, 930))).StatusCode);

        var day = await client.JsonAsync("/api/archive/days/2026-06-10");
        var play = Assert.Single(day.GetProperty("plays").EnumerateArray());
        Assert.Equal("La mienne", play.GetProperty("title").GetString());
        Assert.Equal("segment", play.GetProperty("kind").GetString());
    }

    [Theory]
    [InlineData(Role.Sales)]
    [InlineData(Role.Editor)]
    [InlineData(Role.MusicProgrammer)]
    public async Task Other_roles_do_not_open_the_archive(Role role)
    {
        await using var host = await PortalHost.StartAsync();
        await WriteAsync(host, 0, 100);
        await host.AddShowAsync("Matinale");
        await host.AddUserAsync("x@example.test", otp: false, new Grant(role, null));
        var client = await host.SignInAsync("x@example.test");

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/archive/days/2026-06-10")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Audio(0, 60))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client().GetAsync(Audio(0, 60))).StatusCode);
    }

    [Fact]
    public async Task A_day_shows_its_real_hours_and_its_gaps()
    {
        await using var host = await PortalHost.StartAsync();
        await host.WithDbAsync(async db =>
        {
            db.ArchiveGaps.Add(new()
            {
                StationId = await db.Stations.Select(s => s.Id).SingleAsync(Token),
                StartedAt = new(2026, 3, 29, 0, 59, 50, TimeSpan.Zero),
                EndedAt = new(2026, 3, 29, 1, 0, 7, TimeSpan.Zero),
                Cause = ArchiveGapCause.Stream,
            });
            await db.SaveChangesAsync(Token);
        });
        var (client, _) = await host.AdminAsync();

        var summer = await client.JsonAsync("/api/archive/days/2026-03-29");
        Assert.Equal(23, summer.GetProperty("hours").GetArrayLength());
        var gap = Assert.Single(summer.GetProperty("gaps").EnumerateArray());
        Assert.Equal("2026-03-29T01:59:50+01:00", gap.GetProperty("start").GetString());
        Assert.Equal("2026-03-29T03:00:07+02:00", gap.GetProperty("end").GetString());

        Assert.Equal(25, (await client.JsonAsync("/api/archive/days/2025-10-26"))
            .GetProperty("hours").GetArrayLength());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/archive/days/0001-01-01")).StatusCode);
    }

    [Fact]
    public async Task The_retention_stays_within_its_limits()
    {
        await using var host = await PortalHost.StartAsync();
        var (client, _) = await host.AdminAsync();

        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PutAsync("/api/settings/archive", new { retentionDays = 30 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PutAsync("/api/settings/archive", new { retentionDays = 366 })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await client.PutAsync("/api/settings/archive", new { retentionDays = 180 })).StatusCode);
        Assert.Equal(180, (await client.JsonAsync("/api/settings/station")).GetProperty("archiveRetentionDays").GetInt32());
    }

    private static string Audio(double from, double to) =>
        $"/api/archive/audio?from={_seven.AddSeconds(from):yyyy-MM-ddTHH:mm:ss.fffZ}&to={_seven.AddSeconds(to):yyyy-MM-ddTHH:mm:ss.fffZ}";

    /// <summary>Un fichier de trames muettes, avec sa ligne.</summary>
    private static async Task WriteAsync(PortalHost host, double from, double to)
    {
        var frame = new byte[FrameLength];
        (frame[0], frame[1], frame[2]) = (0xFF, 0xFB, 0x90);
        var count = (int)((to - from) / FrameSeconds);
        var start = _seven.AddSeconds(from);
        await using (var file = File.Create(host.Services.GetRequiredService<ArchiveStorage>().PathOf(start)))
        {
            for (var i = 0; i < count; i++)
            {
                await file.WriteAsync(frame, Token);
            }
        }

        await host.WithDbAsync(async db =>
        {
            db.ArchiveHours.Add(new()
            {
                StationId = await db.Stations.Select(s => s.Id).SingleAsync(Token),
                StartedAt = start,
                DurationMs = (long)(count * FrameSeconds * 1000),
                Sha256 = new string('0', 64),
            });
            await db.SaveChangesAsync(Token);
        });
    }

    /// <summary>Chaque mercredi de 7h à 8h.</summary>
    private static Task PublishAsync(PortalHost host, Guid author, DateTimeOffset at, Guid show) =>
        host.WithDbAsync(async db =>
        {
            var station = await db.Stations.Select(s => s.Id).SingleAsync(Token);
            var version = new ScheduleVersion
            {
                StationId = station,
                AuthorId = author,
                Status = ScheduleStatus.Published,
                Number = await db.ScheduleVersions.CountAsync(Token) + 1,
                PublishedAt = at,
            };
            version.Slots.Add(new()
            {
                StationId = station,
                Key = Guid.CreateVersion7(),
                Day = DayOfWeek.Wednesday,
                Time = new(7, 0),
                DurationMinutes = 60,
                Kind = ScheduleKind.Live,
                ShowId = show,
            });
            db.ScheduleVersions.Add(version);
            await db.SaveChangesAsync(Token);
        });

    private static Task AirAsync(PortalHost host, Guid show, Guid author, string title, double at, bool aired) =>
        host.WithDbAsync(async db =>
        {
            var station = await db.Stations.Select(s => s.Id).SingleAsync(Token);
            var asset = new AudioAsset
            {
                StationId = station,
                OwnerId = author,
                ShowId = show,
                Kind = AudioKind.Segment,
                Title = title,
                Status = AudioStatus.Ready,
            };
            var item = new PlayoutItem
            {
                StationId = station,
                Source = PlayoutSource.Segment,
                Label = title,
                DueAt = _seven.AddSeconds(at),
                WindowEnd = _seven.AddSeconds(at + 300),
                Mode = PlayoutMode.Soft,
                Priority = 1,
                Status = aired ? PlayoutStatus.Aired : PlayoutStatus.Missed,
            };
            db.AddRange(asset, item, new Segment
            {
                StationId = station,
                ShowId = show,
                AuthorId = author,
                SubmittedById = author,
                AudioAssetId = asset.Id,
                Title = title,
                DueAt = item.DueAt,
                WindowEnd = item.WindowEnd,
                Mode = PlayoutMode.Soft,
                Status = SegmentStatus.Scheduled,
                PlayoutItemId = item.Id,
            });
            if (aired)
            {
                db.Plays.Add(new()
                {
                    StationId = station,
                    EventId = $"h24:{title}",
                    Origin = PlayOrigin.H24,
                    StartedAt = item.DueAt,
                    EndedAt = item.DueAt.AddSeconds(30),
                    PlanItemId = item.Id,
                    MediaPosition = 0,
                });
            }

            await db.SaveChangesAsync(Token);
        });
}
