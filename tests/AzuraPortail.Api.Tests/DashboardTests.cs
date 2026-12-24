using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using Xunit;

namespace AzuraPortail.Api.Tests;

/// <summary>Tableau de bord (SOC-02), expiration (CHR-04) et secours (CHR-05) : droits et forme des routes.</summary>
public sealed partial class SegmentRouteTests
{
    [Fact]
    public async Task Dashboard_blocks_follow_the_roles()
    {
        await using var host = await PortalHost.StartAsync();
        var show = await host.AddShowAsync("Météo");
        var other = await host.AddShowAsync("Nocturne");
        var author = await host.AddUserAsync("auteur@example.test", otp: false, new Grant(Role.Contributor, show));
        await host.AddUserAsync("ailleurs@example.test", otp: false, new Grant(Role.Contributor, other));
        await host.AddUserAsync("resp@example.test", otp: true, new Grant(Role.StationManager, null));
        var client = await host.SignInAsync("auteur@example.test");
        var stranger = await host.SignInAsync("ailleurs@example.test");
        var manager = await host.SignInAsync("resp@example.test");
        var days = new[] { "monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday" };
        await manager.PostAsync($"/api/shows/{show}/slots", new { days, time = "07:30:00" });

        var mine = await client.JsonAsync("/api/dashboard");
        var elsewhere = await stranger.JsonAsync("/api/dashboard");
        var all = await manager.JsonAsync("/api/dashboard");

        Assert.NotEmpty(mine.GetProperty("toProvide").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, mine.GetProperty("toApprove").ValueKind);
        Assert.Equal(JsonValueKind.Null, mine.GetProperty("emptySlots").ValueKind);
        Assert.Empty(elsewhere.GetProperty("toProvide").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, all.GetProperty("toProvide").ValueKind);
        Assert.NotEmpty(all.GetProperty("emptySlots").EnumerateArray());

        var sound = await SoundAsync(host, show, author);
        var date = all.GetProperty("emptySlots")[0].GetProperty("date").GetString();
        var slot = all.GetProperty("emptySlots")[0].GetProperty("slotId").GetGuid();
        await client.PostAsync(
            "/api/segments", new { showId = show, soundId = sound, date, time = "07:30:00", slotId = slot });

        var waiting = Assert.Single(
            (await manager.JsonAsync("/api/dashboard")).GetProperty("toApprove").EnumerateArray());
        Assert.NotEqual(Guid.Empty, waiting.GetProperty("segmentId").GetGuid());
    }

    [Fact]
    public async Task Fallback_is_chosen_by_managers_among_the_show_sounds()
    {
        await using var host = await PortalHost.StartAsync();
        var show = await host.AddShowAsync("Météo");
        var other = await host.AddShowAsync("Nocturne");
        var author = await host.AddUserAsync("auteur@example.test", otp: false, new Grant(Role.Contributor, show));
        await host.AddUserAsync("resp@example.test", otp: true, new Grant(Role.StationManager, null));
        var client = await host.SignInAsync("auteur@example.test");
        var manager = await host.SignInAsync("resp@example.test");
        var sound = await SoundAsync(host, show, author);
        var foreign = await SoundAsync(host, other, author);
        await manager.PostAsync($"/api/shows/{show}/slots", new { days = new[] { "monday" }, time = "07:30:00" });
        var slot = (await manager.JsonAsync("/api/slots"))[0].GetProperty("id").GetGuid();
        var url = $"/api/slots/{slot}/fallback";

        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsync(url, new { soundId = sound })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.PutAsync(url, new { soundId = foreign })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PutAsync(url, new { soundId = sound })).StatusCode);
        Assert.Equal(sound, (await manager.JsonAsync("/api/slots"))[0].GetProperty("fallbackSoundId").GetGuid());
    }

    [Fact]
    public async Task Expiry_is_set_in_station_time_by_who_can_edit_the_sound()
    {
        await using var host = await PortalHost.StartAsync();
        var show = await host.AddShowAsync("Météo");
        var author = await host.AddUserAsync("auteur@example.test", otp: false, new Grant(Role.Contributor, show));
        await host.AddUserAsync("autre@example.test", otp: false, new Grant(Role.Contributor, show));
        var client = await host.SignInAsync("auteur@example.test");
        var colleague = await host.SignInAsync("autre@example.test");
        var url = $"/api/sounds/{await SoundAsync(host, show, author)}/expiry";
        var expiry = new { date = "2027-03-28", time = "02:30:00" };

        Assert.Equal(HttpStatusCode.NotFound, (await colleague.PutAsync(url, expiry)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsync(url, new { expiry.date })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsync(url, expiry)).StatusCode);

        // L'heure n'existe pas ce jour-là : premier instant après le saut.
        var view = (await client.JsonAsync("/api/sounds"))[0];
        Assert.Equal("03:00:00", view.GetProperty("expires").GetProperty("time").GetString());
    }
}
