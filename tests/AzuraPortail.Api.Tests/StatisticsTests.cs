using System.Net;
using System.Text;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Music;
using AzuraPortail.Core.Plays;
using AzuraPortail.Core.Schedules;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AzuraPortail.Api.Tests;

/// <summary>Statistiques (PIL-01) et relevé (PIL-03). Mercredi 10 juin 2026 : 7h à Paris = 5h UTC.</summary>
public sealed class StatisticsTests
{
    private static readonly DateTimeOffset _seven = new(2026, 6, 10, 5, 0, 0, TimeSpan.Zero);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_host_only_sees_the_audience_of_their_own_show()
    {
        await using var host = await PortalHost.StartAsync();
        var mine = await host.AddShowAsync("Matinale");
        var other = await host.AddShowAsync("Autre");
        var manager = await host.AddUserAsync("resp@example.test", otp: true, new Grant(Role.StationManager, null));
        await host.AddUserAsync("anim@example.test", otp: false, new Grant(Role.Host, mine));
        await PublishAsync(host, manager, (mine, 7), (other, 8));
        await SampleAsync(host, _seven, 60, 3);
        await SampleAsync(host, _seven.AddHours(1), 60, 9);
        await SampleAsync(host, _seven.AddDays(-7), 120, 2);
        var animator = await host.SignInAsync("anim@example.test");
        const string Url = "/api/statistics/audience?from=2026-06-10&to=2026-06-10";

        var data = await animator.JsonAsync(Url);

        var row = Assert.Single(data.GetProperty("rows").EnumerateArray());
        Assert.Equal("Matinale", row.GetProperty("label").GetString());
        Assert.Equal("2026-06-10T07:00:00+02:00", row.GetProperty("start").GetString());
        // L'enregistreur de l'archive est retiré : 3 connectés, 2 auditeurs.
        Assert.Equal(2, row.GetProperty("average").GetDouble());
        Assert.Equal(1, row.GetProperty("reference").GetDouble());
        Assert.Equal(1, row.GetProperty("delta").GetDouble());
        Assert.False(data.GetProperty("canSeeHours").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await animator.GetAsync(Url + "&view=hour")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await animator.GetAsync("/api/airlog")).StatusCode);

        var station = await host.SignInAsync("resp@example.test");
        Assert.Equal(2, (await station.JsonAsync(Url)).GetProperty("rows").GetArrayLength());
        var csv = await TextAsync(await station.GetAsync(
            "/api/statistics/audience/csv?from=2026-06-10&to=2026-06-10"));
        Assert.Contains("\"Matinale\";\"2\";\"2\";\"60/120\"", csv, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Role.Contributor)]
    [InlineData(Role.Editor)]
    [InlineData(Role.Sales)]
    public async Task Other_roles_have_neither_statistics_nor_the_log(Role role)
    {
        await using var host = await PortalHost.StartAsync();
        await host.AddUserAsync("x@example.test", otp: false, new Grant(role, null));
        var client = await host.SignInAsync("x@example.test");

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/statistics/audience")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/airlog")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/airlog/formats", new { })).StatusCode);
    }

    [Fact]
    public async Task The_log_lists_real_durations_missing_data_and_holes()
    {
        await using var host = await PortalHost.StartAsync();
        await host.AddUserAsync("prog@example.test", otp: false, new Grant(Role.MusicProgrammer, null));
        await TrackAsync(host, "a", "=Titre", composer: "Auteur");
        // Juste avant minuit à Paris le 10, puis dans la journée : seule la seconde diffusion est du 10.
        await PlayAsync(host, "a", new(2026, 6, 9, 21, 59, 0, TimeSpan.Zero), 100);
        await PlayAsync(host, "a", _seven, 100);
        await PlayAsync(host, "gone", _seven.AddSeconds(100), 30);
        var client = await host.SignInAsync("prog@example.test");

        var log = await client.JsonAsync("/api/airlog?from=2026-06-10&to=2026-06-10");

        Assert.Equal(2, log.GetProperty("total").GetInt32());
        var first = log.GetProperty("lines")[0];
        Assert.Equal("2026-06-10T07:00:00+02:00", first.GetProperty("start").GetString());
        Assert.Equal("00:01:40", first.GetProperty("duration").GetString());
        Assert.True(first.GetProperty("cut").GetBoolean());
        var incomplete = log.GetProperty("incomplete").EnumerateArray().ToList();
        Assert.Equal(2, incomplete.Count);
        Assert.Contains(incomplete, t => t.GetProperty("fields").EnumerateArray()
            .Any(f => f.GetString() == "title"));
        Assert.Contains(log.GetProperty("gaps").EnumerateArray(), g => g.GetProperty("kind").GetString() == "silence");

        var csv = await TextAsync(await client.GetAsync("/api/airlog/csv?from=2026-06-10&to=2026-06-10"));
        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);
        Assert.Contains("\"'=Titre\";\"Groupe\";\"Auteur\"", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_format_made_on_screen_drives_the_export_and_is_logged()
    {
        await using var host = await PortalHost.StartAsync();
        await host.AddUserAsync("prog@example.test", otp: false, new Grant(Role.MusicProgrammer, null));
        await TrackAsync(host, "a", "Chanson");
        await PlayAsync(host, "a", _seven, 100);
        await PlayAsync(host, "a", _seven.AddHours(1), 60);
        var client = await host.SignInAsync("prog@example.test");
        var request = new
        {
            name = "SACEM",
            layout = new
            {
                columns = new object[]
                {
                    new { field = "text", header = "Code", value = "R-42" },
                    new { field = "title", header = "Oeuvre" },
                    new { field = "count", header = "Passages" },
                    new { field = "total_duration", header = "Secondes" },
                },
                grouping = "title",
                separator = "comma",
                dateFormat = "iso",
                durationFormat = "seconds",
                hasHeader = true,
            },
        };

        var created = await client.PostAsync("/api/airlog/formats", request);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var id = (await created.Content.ReadAsStringAsync(Token));
        var format = JsonDocument.Parse(id).RootElement.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync("/api/airlog/formats", request)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(
            "/api/airlog/formats", new { name = "Vide", layout = new { columns = Array.Empty<object>() } })).StatusCode);

        var csv = await TextAsync(await client.GetAsync(
            $"/api/airlog/csv?from=2026-06-10&to=2026-06-10&format={format}"));

        Assert.Equal("\"Code\",\"Oeuvre\",\"Passages\",\"Secondes\"\r\n\"R-42\",\"Chanson\",\"2\",\"160\"\r\n", csv);
        await host.WithDbAsync(async db => Assert.Equal(
            1, await db.AuditEntries.CountAsync(e => e.Action == "airlog_format.created", Token)));
    }

    private static async Task<string> TextAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType!.MediaType);
        var bytes = await response.Content.ReadAsByteArrayAsync(Token);
        return Encoding.UTF8.GetString(bytes[3..]);
    }

    private static Task SampleAsync(PortalHost host, DateTimeOffset from, int count, int connected) =>
        host.WithDbAsync(async db =>
        {
            var station = await db.Stations.Select(s => s.Id).SingleAsync(Token);
            db.ListenerSamples.AddRange(Enumerable.Range(0, count).Select(i => new ListenerSample
            {
                StationId = station,
                At = from.AddSeconds(30 * i),
                Listeners = connected,
                IsLive = false,
                IsRecorderListening = true,
            }));
            await db.SaveChangesAsync(Token);
        });

    private static Task TrackAsync(PortalHost host, string media, string title, string? composer = null) =>
        host.WithDbAsync(async db =>
        {
            var station = await db.Stations.Select(s => s.Id).SingleAsync(Token);
            var track = new Track
            {
                StationId = station,
                AzuraCastId = 1,
                MediaRef = media,
                Path = media + ".mp3",
                Title = title,
                Artist = "Groupe",
                Composer = composer,
                LengthMs = 200_000,
            };
            db.Tracks.Add(track);
            db.TrackMedia.Add(new() { StationId = station, TrackId = track.Id, MediaRef = media });
            await db.SaveChangesAsync(Token);
        });

    private static Task PlayAsync(PortalHost host, string media, DateTimeOffset at, int seconds) =>
        host.WithDbAsync(async db =>
        {
            db.Plays.Add(new()
            {
                StationId = await db.Stations.Select(s => s.Id).SingleAsync(Token),
                EventId = "h24:" + at.ToUnixTimeSeconds(),
                Origin = PlayOrigin.H24,
                StartedAt = at,
                EndedAt = at.AddSeconds(seconds),
                MediaRef = media,
            });
            await db.SaveChangesAsync(Token);
        });

    /// <summary>Chaque mercredi, une heure par émission, publiée un mois avant.</summary>
    private static Task PublishAsync(PortalHost host, Guid author, params (Guid Show, int Hour)[] slots) =>
        host.WithDbAsync(async db =>
        {
            var station = await db.Stations.Select(s => s.Id).SingleAsync(Token);
            var version = new ScheduleVersion
            {
                StationId = station,
                AuthorId = author,
                Status = ScheduleStatus.Published,
                Number = 1,
                PublishedAt = _seven.AddDays(-30),
            };
            foreach (var (show, hour) in slots)
            {
                version.Slots.Add(new()
                {
                    StationId = station,
                    Key = Guid.CreateVersion7(),
                    Day = DayOfWeek.Wednesday,
                    Time = new(hour, 0),
                    DurationMinutes = 60,
                    Kind = ScheduleKind.Live,
                    ShowId = show,
                });
            }

            db.ScheduleVersions.Add(version);
            await db.SaveChangesAsync(Token);
        });
}
