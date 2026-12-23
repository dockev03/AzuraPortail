using System.Net;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audit;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;
using Xunit;

namespace AzuraPortail.Api.Tests;

public sealed class ShowSheetTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Members_of_a_segment_get_their_rights_on_it()
    {
        await using var host = await PortalHost.StartAsync();
        var show = await host.AddShowAsync("Info diététique");
        var other = await host.AddShowAsync("Nocturne");
        var first = await host.AddUserAsync("un@example.test", otp: false, new Grant(Role.Host, other));
        var second = await host.AddUserAsync("deux@example.test", otp: false);
        var (admin, _) = await host.AdminAsync();

        var response = await admin.PutAsync($"/api/shows/{show}/members", new
        {
            members = new[] { new { userId = first, role = "host" }, new { userId = second, role = "contributor" } },
        });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var view = await admin.JsonAsync($"/api/shows/{show}");
        Assert.Equal(["deux", "un"],
            view.GetProperty("members").EnumerateArray().Select(m => m.GetProperty("name").GetString()));
        var client = await host.SignInAsync("deux@example.test");
        Assert.True((await client.JsonAsync($"/api/shows/{show}")).GetProperty("canDeposit").GetBoolean());

        await admin.PutAsync($"/api/shows/{show}/members", new { members = Array.Empty<object>() });

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/shows/{show}")).StatusCode);
        await host.WithDbAsync(async db =>
        {
            // Le rôle sur l'autre émission ne bouge pas, et chaque changement est au journal.
            Assert.Equal(other, (await db.RoleGrants.SingleAsync(g => g.UserId == first, Token)).ShowId);
            Assert.Equal(4,
                await db.AuditEntries.CountAsync(e => e.Action == AuditActions.AccountRolesChanged, Token));
        });
    }

    [Fact]
    public async Task Only_hosts_and_contributors_can_be_listed()
    {
        await using var host = await PortalHost.StartAsync();
        var show = await host.AddShowAsync("Météo");
        var user = await host.AddUserAsync("un@example.test", otp: false);
        var (admin, _) = await host.AdminAsync();

        var response = await admin.PutAsync(
            $"/api/shows/{show}/members", new { members = new[] { new { userId = user, role = "admin" } } });

        Assert.Equal("invalid_roles", await PortalClient.CodeAsync(response));
    }

    [Fact]
    public async Task Photo_is_reencoded_reduced_and_served_to_members_only()
    {
        await using var host = await PortalHost.StartAsync();
        var show = await host.AddShowAsync("Info littéraire");
        await host.AddUserAsync("ailleurs@example.test", otp: false);
        var (admin, _) = await host.AdminAsync();
        using var bitmap = new SKBitmap(2000, 1000);
        bitmap.Erase(SKColors.Red);
        using var photo = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);

        var sent = await admin.PutBytesAsync($"/api/shows/{show}/image", photo.ToArray());
        var bad = await admin.PutBytesAsync($"/api/shows/{show}/image", [1, 2, 3]);

        Assert.Equal(HttpStatusCode.NoContent, sent.StatusCode);
        Assert.Equal("invalid_picture", await PortalClient.CodeAsync(bad));
        var url = (await admin.JsonAsync($"/api/shows/{show}")).GetProperty("image").GetString()!;
        var image = await admin.GetAsync(url);
        using var stored = SKBitmap.Decode(await image.Content.ReadAsByteArrayAsync(Token));
        Assert.Equal((512, 256), (stored.Width, stored.Height));
        var stranger = await host.SignInAsync("ailleurs@example.test");
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/shows/{show}/image")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(url)).StatusCode);
    }
}
