using System.Net;
using System.Text;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Statistics;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AzuraPortail.Api.Tests;

/// <summary>Historique d'audience (PIL-06). Nous sommes le mercredi 10 juin 2026.</summary>
public sealed class ListenerHistoryTests
{
    private const string Url = "/api/statistics/history";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_host_reads_their_own_shows_and_segments_only()
    {
        await using var host = await StartAsync();
        var show = await host.AddShowAsync("Matinale");
        var segment = await host.AddShowAsync("Météo");
        var other = await host.AddShowAsync("Autre");
        await host.WithDbAsync(db => db.Shows.Where(s => s.Id == segment)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Kind, ShowKind.Segment), Token));
        await host.AddUserAsync(
            "anim@example.test", otp: false, new Grant(Role.Host, show), new Grant(Role.Host, segment));
        await host.AddUserAsync("large@example.test", otp: false, new Grant(Role.Host, null));
        await host.AddUserAsync("resp@example.test", otp: true, new Grant(Role.StationManager, null));
        await host.AddUserAsync("admin@example.test", otp: true, new Grant(Role.Admin, null));
        foreach (var id in new Guid?[] { null, show, segment, other })
        {
            await ArchiveAsync(host, Row(StatSpan.Day, new(2026, 6, 1), 5, id));
        }

        const string Dates = "from=2026-06-01&to=2026-06-01";
        var animator = await host.SignInAsync("anim@example.test");
        foreach (var route in new[] { Url, Url + "/csv" })
        {
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(animator, $"{route}?{Dates}&showId={show}"));
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(animator, $"{route}?{Dates}&showId={segment}"));
            Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(animator, $"{route}?{Dates}&showId={other}"));
            // Le refus ne dit pas si l'émission existe.
            Assert.Equal(
                HttpStatusCode.Forbidden, await StatusAsync(animator, $"{route}?{Dates}&showId={Guid.NewGuid()}"));
            Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(animator, $"{route}?{Dates}"));
        }

        var scopes = await animator.JsonAsync(Url + "/scopes");
        Assert.False(scopes.GetProperty("canSeeStation").GetBoolean());
        Assert.Equal(["Matinale", "Météo"], Names(scopes));

        // Animateur de toutes les émissions : toujours pas la station.
        var large = await host.SignInAsync("large@example.test");
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(large, $"{Url}?{Dates}"));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(large, $"{Url}?{Dates}&showId={other}"));

        foreach (var email in new[] { "resp@example.test", "admin@example.test" })
        {
            var client = await host.SignInAsync(email);
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, $"{Url}?{Dates}"));
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, $"{Url}/csv?{Dates}"));
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, $"{Url}?{Dates}&showId={other}"));
            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(client, $"{Url}?{Dates}&showId={Guid.NewGuid()}"));
            scopes = await client.JsonAsync(Url + "/scopes");
            Assert.True(scopes.GetProperty("canSeeStation").GetBoolean());
            Assert.Equal(3, scopes.GetProperty("shows").GetArrayLength());
        }
    }

    [Theory]
    [InlineData(Role.Contributor)]
    [InlineData(Role.Editor)]
    [InlineData(Role.MusicProgrammer)]
    [InlineData(Role.Sales)]
    public async Task Other_roles_have_no_history(Role role)
    {
        await using var host = await StartAsync();
        var show = await host.AddShowAsync("Matinale");
        await host.AddUserAsync("x@example.test", otp: false, new Grant(role, null));
        var client = await host.SignInAsync("x@example.test");

        foreach (var url in new[] { Url, $"{Url}?showId={show}", Url + "/csv", Url + "/scopes" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(client, url));
        }
    }

    [Fact]
    public async Task Holes_keep_their_cause_and_a_proven_zero_stays_a_zero()
    {
        await using var host = await StartAsync();
        var client = await ManagerAsync(host);
        await ArchiveAsync(
            host,
            Row(StatSpan.Day, new(2026, 6, 2), 5),
            Hole(StatSpan.Day, new(2026, 6, 3), StatCause.Expired),
            Hole(StatSpan.Day, new(2026, 6, 4), StatCause.Purged),
            Hole(StatSpan.Day, new(2026, 6, 5), StatCause.Unproven),
            Row(StatSpan.Day, new(2026, 6, 6), 0));

        var data = await client.JsonAsync(Url + "?from=2026-06-01&to=2026-06-30");

        var figures = Figures(data);
        // Le 7 n'est pas collecté, le 10 est en cours ; les jours à venir ne sont pas des trous.
        Assert.Equal(
            ["no_record", null, "expired", "purged", "unproven", null, "pending", "pending", "pending", "pending"],
            figures.Select(f => f.GetProperty("cause").GetString()));
        Assert.All(figures.Where(f => f.GetProperty("cause").GetString() is not null), f =>
        {
            Assert.Equal("missing", f.GetProperty("status").GetString());
            Assert.Equal(JsonValueKind.Null, f.GetProperty("audience").ValueKind);
            Assert.Equal(JsonValueKind.Null, f.GetProperty("bots").ValueKind);
        });
        Assert.Equal(0, figures[5].GetProperty("audience").GetProperty("listeners").GetInt32());
        Assert.Equal(0.95, figures[1].GetProperty("coverage").GetDouble());
        // Les robots restent à part.
        Assert.Equal(5, figures[1].GetProperty("audience").GetProperty("listeners").GetInt32());
        Assert.Equal(1, figures[1].GetProperty("bots").GetProperty("listeners").GetInt32());

        var average = data.GetProperty("dailyAverage");
        Assert.Equal((2, 9), (average.GetProperty("days").GetInt32(), average.GetProperty("calendarDays").GetInt32()));
        Assert.Equal(2.5, average.GetProperty("listeners").GetDouble());
        Assert.Equal(0.95, average.GetProperty("coverage").GetDouble(), 6);
    }

    [Fact]
    public async Task A_show_without_figures_is_not_said_to_be_off_the_air()
    {
        await using var host = await StartAsync();
        var client = await ManagerAsync(host);
        var show = await host.AddShowAsync("Matinale");
        await ArchiveAsync(
            host,
            Hole(StatSpan.Day, new(2026, 6, 1), StatCause.Expired),
            Row(StatSpan.Day, new(2026, 6, 2), 5),
            Row(StatSpan.Day, new(2026, 6, 3), 5),
            Row(StatSpan.Day, new(2026, 6, 3), 4, show));

        var data = await client.JsonAsync($"{Url}?from=2026-06-01&to=2026-06-04&showId={show}");

        Assert.Equal("Matinale", data.GetProperty("showName").GetString());
        Assert.Equal(
            ["expired", "no_record", null, "pending"],
            Figures(data).Select(f => f.GetProperty("cause").GetString()));
    }

    [Fact]
    public async Task Unique_listeners_of_a_month_are_never_a_sum_of_its_days()
    {
        await using var host = await StartAsync();
        var client = await ManagerAsync(host);
        await ArchiveAsync(
            host,
            [.. Enumerable.Range(1, 31).Select(day => Row(StatSpan.Day, new(2026, 5, day), 10)),
                Row(StatSpan.Month, new(2026, 5, 1), 12)]);

        var data = await client.JsonAsync(Url + "?span=month&from=2026-05-10&to=2026-05-20");

        var month = Assert.Single(Figures(data));
        Assert.Equal("2026-05-01", month.GetProperty("startsOn").GetString());
        Assert.Equal("2026-05-31", month.GetProperty("endsOn").GetString());
        Assert.Equal(12, month.GetProperty("audience").GetProperty("listeners").GetInt32());
        Assert.Equal(10, data.GetProperty("dailyAverage").GetProperty("listeners").GetDouble());
        // Aucun total sur la réponse, seulement des périodes et des moyennes.
        Assert.False(data.TryGetProperty("totals", out _));
    }

    [Fact]
    public async Task A_year_is_compared_only_where_both_sides_have_figures()
    {
        await using var host = await StartAsync();
        var client = await ManagerAsync(host);
        await ArchiveAsync(
            host,
            Row(StatSpan.Month, new(2025, 4, 1), 20),
            Hole(StatSpan.Month, new(2025, 5, 1), StatCause.Purged),
            Row(StatSpan.Month, new(2026, 4, 1), 15),
            Row(StatSpan.Month, new(2026, 5, 1), 30),
            Row(StatSpan.Day, new(2025, 4, 1), 8),
            Row(StatSpan.Day, new(2026, 4, 1), 6),
            Row(StatSpan.Day, new(2026, 6, 1), 100)); // juin est entamé : hors moyenne

        var data = await client.JsonAsync(Url + "?span=month&from=2026-04-01&to=2026-06-30&compare=true");

        var periods = data.GetProperty("periods").EnumerateArray().ToList();
        Assert.Equal(3, periods.Count);
        Assert.Equal(-5, periods[0].GetProperty("delta").GetProperty("listeners").GetInt32());
        Assert.Equal(0.95, periods[0].GetProperty("yearBefore").GetProperty("coverage").GetDouble());
        Assert.Equal("purged", periods[1].GetProperty("yearBefore").GetProperty("cause").GetString());
        Assert.Equal(JsonValueKind.Null, periods[1].GetProperty("delta").ValueKind);
        Assert.Equal(6, data.GetProperty("dailyAverage").GetProperty("listeners").GetDouble());
        Assert.Equal(8, data.GetProperty("yearBeforeDailyAverage").GetProperty("listeners").GetDouble());

        var csv = await CsvAsync(client, "?span=month&from=2026-04-01&to=2026-05-31&compare=true");
        Assert.Equal(3, csv.Length);
        Assert.Equal(csv[0].Split(';').Length, csv[1].Split(';').Length);
        Assert.StartsWith(
            "\"Toute la station\";\"01/04/2026\";\"30/04/2026\";\"\";\"95\";\"15\";\"30\";\"0,5\"",
            csv[1],
            StringComparison.Ordinal);
        Assert.EndsWith("\"-5\";\"-10\";\"-0,17\"", csv[1], StringComparison.Ordinal);
        Assert.Contains("\"Écoutes disparues d'AzuraCast\";\"0\";\"\";\"\";\"\"", csv[2], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_breakdown_belongs_to_each_period_and_bots_stay_out_of_the_others()
    {
        await using var host = await StartAsync();
        var client = await ManagerAsync(host);
        var row = Row(StatSpan.Day, new(2026, 6, 1), 5);
        row.Lines.AddRange(
        [
            Line("city", "Caen", 2, "FR", "Normandy"),
            Line("city", "=Ville", 3, "FR", "Normandy"),
            Line("city", "", 1),
            Line("bot", "Robot", 1),
        ]);
        await ArchiveAsync(
            host, row, Hole(StatSpan.Day, new(2026, 6, 2), StatCause.Purged), Row(StatSpan.Day, new(2026, 6, 3), 0));
        const string Dates = "?from=2026-06-01&to=2026-06-03&breakdown=";

        var periods = (await client.JsonAsync(Url + Dates + "city")).GetProperty("periods").EnumerateArray().ToList();

        Assert.Equal(["=Ville", "Caen", ""], periods[0].GetProperty("breakdown").EnumerateArray()
            .Select(l => l.GetProperty("value").GetString()));
        Assert.Equal(JsonValueKind.Null, periods[1].GetProperty("breakdown").ValueKind);
        Assert.Equal(0, periods[2].GetProperty("breakdown").GetArrayLength());

        var csv = await CsvAsync(client, Dates + "city");
        Assert.Equal(6, csv.Length);
        Assert.Contains("\"Ville\";\"FR\";\"Normandy\";\"'=Ville\";\"3\"", csv[1], StringComparison.Ordinal);
        Assert.Contains("\"Ville\";\"\";\"\";\"Inconnu\";\"1\"", csv[3], StringComparison.Ordinal);
        Assert.Contains("\"Écoutes disparues d'AzuraCast\"", csv[4], StringComparison.Ordinal);
        Assert.EndsWith("\"\";\"\";\"\";\"\"", csv[4], StringComparison.Ordinal);
        Assert.EndsWith("\"\";\"0\";\"0\";\"0\"", csv[5], StringComparison.Ordinal);

        var bots = await CsvAsync(client, Dates + "bot");
        Assert.Contains("\"Robot\";\"\";\"\";\"Robot\";\"1\"", bots[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Every_word_of_the_file_is_translated()
    {
        await using var host = await StartAsync();
        var client = await ManagerAsync(host);
        var row = Row(StatSpan.Day, new(2026, 6, 1), 5);
        row.Lines.AddRange(new[] { "mobile", "desktop", "player", "" }.Select(d => Line("device", d, 1)));
        await ArchiveAsync(
            host,
            row,
            Hole(StatSpan.Day, new(2026, 6, 2), StatCause.Expired),
            Hole(StatSpan.Day, new(2026, 6, 3), StatCause.Unproven));

        foreach (var query in StatDimension.All.Select(d => "&breakdown=" + d).Append("&compare=true"))
        {
            var csv = await CsvAsync(client, "?from=2026-05-31&to=2026-06-10" + query);
            Assert.DoesNotContain(csv, line => line.Contains("history.csv", StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData("?span=year")]
    [InlineData("?breakdown=ip")]
    [InlineData("?from=2026-06-02&to=2026-06-01")]
    [InlineData("?from=2027-06-01&to=2027-06-02")] // à venir
    [InlineData("?from=2025-06-01&to=2026-06-02")] // 367 jours
    [InlineData("?from=2026-01-01&to=2026-04-03&breakdown=city")] // 93 périodes
    [InlineData("?span=month&from=2016-01-01&to=2026-01-01")] // 121 mois
    [InlineData("?from=0001-01-01&to=0001-01-02&compare=true")]
    public async Task Bad_or_too_wide_requests_are_refused(string query)
    {
        await using var host = await StartAsync();
        var client = await ManagerAsync(host);

        var response = await client.GetAsync(Url + query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(
            "statistics_history_invalid", await response.Content.ReadAsStringAsync(Token), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("?span=week&from=2016-06-13&to=2026-06-10&compare=true")]
    [InlineData("?span=month&from=2016-07-01&to=2026-06-10&compare=true")]
    [InlineData("?from=2025-06-10&to=2026-06-10&compare=true")]
    public async Task An_empty_history_answers_with_holes(string query)
    {
        await using var host = await StartAsync();
        var client = await ManagerAsync(host);

        var figures = Figures(await client.JsonAsync(Url + query));

        Assert.NotEmpty(figures);
        Assert.All(figures, f => Assert.Equal("missing", f.GetProperty("status").GetString()));
    }

    private static async Task<PortalHost> StartAsync()
    {
        var host = await PortalHost.StartAsync();
        host.Time.Now = new(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);
        return host;
    }

    private static async Task<PortalClient> ManagerAsync(PortalHost host)
    {
        await host.AddUserAsync("resp@example.test", otp: true, new Grant(Role.StationManager, null));
        return await host.SignInAsync("resp@example.test");
    }

    private static async Task<HttpStatusCode> StatusAsync(PortalClient client, string url) =>
        (await client.GetAsync(url)).StatusCode;

    private static List<JsonElement> Figures(JsonElement data) =>
        [.. data.GetProperty("periods").EnumerateArray().Select(p => p.GetProperty("figures"))];

    private static IEnumerable<string?> Names(JsonElement scopes) =>
        scopes.GetProperty("shows").EnumerateArray().Select(s => s.GetProperty("name").GetString());

    private static async Task<string[]> CsvAsync(PortalClient client, string query)
    {
        var response = await client.GetAsync(Url + "/csv" + query);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType!.MediaType);
        return Encoding.UTF8.GetString((await response.Content.ReadAsByteArrayAsync(Token))[3..])
            .Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>La station est posée par <see cref="ArchiveAsync"/>.</summary>
    private static ListenerStatPeriod Row(string span, DateOnly startsOn, int listeners, Guid? show = null) => new()
    {
        StationId = Guid.Empty,
        ShowId = show,
        Span = span,
        StartsOn = startsOn,
        Status = StatStatus.Collected,
        Coverage = 0.95,
        AirSeconds = 3600,
        Listeners = listeners,
        Connections = listeners * 2,
        ListenSeconds = listeners * 120,
        BotListeners = 1,
        BotConnections = 1,
        BotSeconds = 3600,
    };

    private static ListenerStatPeriod Hole(string span, DateOnly startsOn, string cause) => new()
    {
        StationId = Guid.Empty,
        Span = span,
        StartsOn = startsOn,
        Status = StatStatus.Missing,
        Cause = cause,
        Coverage = 0,
        AirSeconds = 86_400,
    };

    private static ListenerStatLine Line(
        string dimension, string value, int listeners, string? country = null, string? region = null) => new()
        {
            StationId = Guid.Empty,
            Dimension = dimension,
            Country = country,
            Region = region,
            Value = value,
            Listeners = listeners,
            Connections = listeners,
            ListenSeconds = listeners * 60,
        };

    private static Task ArchiveAsync(PortalHost host, params ListenerStatPeriod[] rows) =>
        host.WithDbAsync(async db =>
        {
            var station = await db.Stations.Select(s => s.Id).SingleAsync(Token);
            db.ListenerStatPeriods.AddRange(rows);
            foreach (var entry in db.ChangeTracker.Entries<StationEntity>().ToList())
            {
                entry.Property(e => e.StationId).CurrentValue = station;
            }

            await db.SaveChangesAsync(Token);
        });
}
