using System.Net;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Ads;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AzuraPortail.Api.Tests;

/// <summary>Passages de la semaine sur l'accueil (PUB-06) : droits, états comptés et bornes de la semaine.</summary>
public sealed class AdActivityTests
{
    private const string Url = "/api/campaigns/activity";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Only_those_who_read_advertising_get_the_week()
    {
        await using var host = await PortalHost.StartAsync();
        var (sales, manager) = await AdTests.TeamAsync(host);
        var show = await host.AddShowAsync("Matinale");
        await host.AddUserAsync("animateur@example.test", otp: false, new Grant(Role.Host, show));
        await host.AddUserAsync("chroniqueur@example.test", otp: false, new Grant(Role.Contributor, show));

        Assert.Equal(HttpStatusCode.OK, (await sales.GetAsync(Url)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync(Url)).StatusCode);
        foreach (var email in new[] { "animateur@example.test", "chroniqueur@example.test" })
        {
            var client = await host.SignInAsync(email);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Url)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client().GetAsync(Url)).StatusCode);
    }

    [Fact]
    public async Task Each_state_is_counted_once_and_withdrawn_airings_are_left_out()
    {
        await using var host = await PortalHost.StartAsync();
        var (sales, manager) = await AdTests.TeamAsync(host);
        var advertiser = await AdTests.AdvertiserAsync(sales);
        var campaign = await AdTests.CampaignAsync(sales, advertiser);
        // Mercredi 10 juin 2026.
        await ScreensAsync(host, sales, manager, campaign, new DateOnly(2026, 6, 10),
            AdPlacementStatus.Aired, AdPlacementStatus.Aired, AdPlacementStatus.Planned,
            AdPlacementStatus.Missed, AdPlacementStatus.MadeGood,
            AdPlacementStatus.Cancelled, AdPlacementStatus.Excluded);

        var week = await sales.JsonAsync(Url);

        Assert.Equal("2026-06-10", week.GetProperty("today").GetString());
        var days = week.GetProperty("days").EnumerateArray().ToList();
        Assert.Equal(7, days.Count);
        Assert.Equal("2026-06-08", days[0].GetProperty("date").GetString());
        Assert.Equal("2026-06-14", days[6].GetProperty("date").GetString());
        Assert.Equal((2, 1, 2), Counts(days[2]));
        Assert.All(days.Where((_, index) => index != 2), day => Assert.Equal((0, 0, 0), Counts(day)));
    }

    // La semaine suit la date de la station (Paris), pas la date UTC, changements d'heure compris.
    [Theory]
    [InlineData("2026-06-14T21:59:00Z", "2026-06-08")] // dimanche 23h59
    [InlineData("2026-06-14T22:00:00Z", "2026-06-15")] // lundi 0h
    [InlineData("2026-03-29T21:59:00Z", "2026-03-23")] // dimanche du passage à l'heure d'été, 23h59
    [InlineData("2026-03-29T22:00:00Z", "2026-03-30")]
    [InlineData("2026-10-25T22:59:00Z", "2026-10-19")] // dimanche du passage à l'heure d'hiver, 23h59
    [InlineData("2026-10-25T23:00:00Z", "2026-10-26")]
    public async Task The_week_starts_on_monday_at_the_station(string now, string monday)
    {
        await using var host = await PortalHost.StartAsync();
        await host.AddUserAsync("commercial@example.test", otp: false, new Grant(Role.Sales, null));
        host.Time.Now = DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture);
        var sales = await host.SignInAsync("commercial@example.test");

        var days = (await sales.JsonAsync(Url)).GetProperty("days");

        Assert.Equal(monday, days[0].GetProperty("date").GetString());
        Assert.Equal(7, days.GetArrayLength());
    }

    private static (int Aired, int Planned, int Missed) Counts(JsonElement day) => (
        day.GetProperty("aired").GetInt32(),
        day.GetProperty("planned").GetInt32(),
        day.GetProperty("missed").GetInt32());

    /// <summary>Un écran par passage : une campagne n'y figure qu'une fois.</summary>
    private static async Task ScreensAsync(
        PortalHost host, PortalClient sales, PortalClient manager, Guid campaign, DateOnly date,
        params string[] statuses)
    {
        var jingle = await AdBreakTests.JingleAsync(manager);
        await AdTests.DepositSpotAsync(sales, campaign, await AdTests.ToneAsync());
        await host.RunJobsAsync();
        await host.WithDbAsync(async db =>
        {
            var spot = await db.Spots.SingleAsync(s => s.CampaignId == campaign, Token);
            foreach (var (status, index) in statuses.Select((status, index) => (status, index)))
            {
                var template = new AdBreakTemplate
                {
                    StationId = spot.StationId,
                    Name = $"Écran {index}",
                    Days = 0b111_1111,
                    Time = new TimeOnly(8 + index, 0),
                    Mode = "soft",
                    ToleranceMinutes = 5,
                    MaxSeconds = 60,
                    OpeningJingleId = jingle,
                    ClosingJingleId = jingle,
                    IsActive = false,
                };
                var due = new DateTimeOffset(date.ToDateTime(template.Time), TimeSpan.Zero);
                var screen = new AdBreak
                {
                    StationId = spot.StationId,
                    TemplateId = template.Id,
                    Date = date,
                    Name = template.Name,
                    DueAt = due,
                    WindowEnd = due.AddMinutes(5),
                    Mode = template.Mode,
                    MaxSeconds = template.MaxSeconds,
                    OpeningJingleId = jingle,
                    ClosingJingleId = jingle,
                };
                screen.Placements.Add(new AdPlacement
                {
                    AdBreakId = screen.Id,
                    Position = 0,
                    CampaignId = campaign,
                    SpotId = spot.Id,
                    DurationMs = 20_000,
                    Status = status,
                });
                db.Add(template);
                db.Add(screen);
            }

            await db.SaveChangesAsync(Token);
        });
    }
}
