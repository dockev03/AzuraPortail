using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using AzuraPortail.Api.Accounts;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audit;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;
using Xunit;

namespace AzuraPortail.Api.Tests;

public sealed class StationTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static object Identity(string name = "Radio Essai", string timeZone = "Europe/Paris") =>
        new { name, slogan = "La voix d'ici", timeZone, language = "fr" };

    private static object Theme(string primary = "#1e66f5", string appearance = "auto") =>
        new { primary, secondary = "#0B0B77", appearance, radius = "small", density = "compact" };

    [Fact]
    public async Task Identity_is_saved_logged_and_shown_to_anonymous_visitors()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();

        Assert.Equal(HttpStatusCode.NoContent,
            (await admin.PutAsync("/api/settings/station", Identity(timeZone: "America/Montreal"))).StatusCode);

        var branding = await host.Client().JsonAsync("/api/branding");
        Assert.Equal("Radio Essai", branding.GetProperty("name").GetString());
        Assert.Equal("La voix d'ici", branding.GetProperty("slogan").GetString());
        Assert.Equal("America/Montreal", branding.GetProperty("timeZone").GetString());
        var entry = Assert.Single(await LogAsync(admin, AuditActions.StationUpdated));
        Assert.Equal("Test", entry.GetProperty("before").GetProperty("name").GetString());
        Assert.Equal("America/Montreal", entry.GetProperty("after").GetProperty("timeZone").GetString());

        // Les e-mails suivants portent le nouveau nom, sans redémarrage.
        await host.AddUserAsync("nouveau@example.test", otp: false);
        await host.RunJobsAsync();
        Assert.Equal("Radio Essai", host.Mail.Sent[^1].FromName);
    }

    [Fact]
    public async Task The_airing_threshold_has_a_default_is_bounded_and_logged()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        Assert.Equal(95,
            (await admin.JsonAsync("/api/settings/station")).GetProperty("adMinAiredPercent").GetInt32());
        foreach (var wrong in new[] { 49, 101 })
        {
            Assert.Equal(HttpStatusCode.BadRequest,
                (await admin.PutAsync("/api/settings/ads", new { minAiredPercent = wrong })).StatusCode);
        }

        Assert.Equal(HttpStatusCode.NoContent,
            (await admin.PutAsync("/api/settings/ads", new { minAiredPercent = 90 })).StatusCode);
        var entry = Assert.Single(await LogAsync(admin, AuditActions.StationAdThresholdChanged));
        Assert.Equal(90, entry.GetProperty("after").GetProperty("percent").GetInt32());
    }

    [Fact]
    public async Task Loudness_target_has_a_default_is_bounded_and_logged()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        var loudness = (await admin.JsonAsync("/api/settings/station")).GetProperty("loudness");
        Assert.Equal(-16, loudness.GetProperty("lufs").GetDouble());
        Assert.Equal(-1, loudness.GetProperty("peakDb").GetDouble());

        foreach (var wrong in new[] { new { lufs = -5.0, peakDb = -1.0 }, new { lufs = -16.0, peakDb = 1.0 } })
        {
            Assert.Equal(HttpStatusCode.BadRequest,
                (await admin.PutAsync("/api/settings/loudness", wrong)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.NoContent,
            (await admin.PutAsync("/api/settings/loudness", new { lufs = -14, peakDb = -1 })).StatusCode);

        loudness = (await admin.JsonAsync("/api/settings/station")).GetProperty("loudness");
        Assert.Equal(-14, loudness.GetProperty("lufs").GetDouble());
        Assert.Single(await LogAsync(admin, AuditActions.StationLoudnessChanged));

        await host.AddUserAsync("chronique@example.test", otp: false);
        var other = await host.SignInAsync("chronique@example.test");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await other.PutAsync("/api/settings/loudness", new { lufs = -16, peakDb = -1 })).StatusCode);
    }

    [Fact]
    public async Task Wrong_identity_is_refused_with_a_stable_code()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();

        await AssertRefusedAsync(await admin.PutAsync("/api/settings/station", Identity(timeZone: "Mars/Base")),
            "invalid_time_zone");
        await AssertRefusedAsync(await admin.PutAsync("/api/settings/station", Identity(name: "  ")),
            "invalid_request");
        await AssertRefusedAsync(await admin.PutAsync("/api/settings/station", Identity(name: "A\r\nBcc: x")),
            "invalid_request");
        Assert.Empty(await LogAsync(admin, AuditActions.StationUpdated));
    }

    [Fact]
    public async Task Theme_reaches_the_public_style_sheet_and_can_be_reset()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        var visitor = host.Client();
        Assert.Contains("--color-primary: #FA7168;", await CssAsync(visitor));

        Assert.Equal(HttpStatusCode.NoContent,
            (await admin.PutAsync("/api/settings/theme", Theme(appearance: "dark"))).StatusCode);

        var css = await CssAsync(visitor);
        Assert.Contains("--color-primary: #1E66F5;", css);
        Assert.Contains("--radius-card: 6px;", css);
        Assert.Contains("--space: 12px;", css);
        var settings = (await admin.JsonAsync("/api/settings/station")).GetProperty("theme");
        Assert.Equal("dark", settings.GetProperty("settings").GetProperty("appearance").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync("/api/settings/theme")).StatusCode);
        Assert.Contains("--color-primary: #FA7168;", await CssAsync(visitor));
        Assert.Equal(2, (await LogAsync(admin, AuditActions.StationThemeChanged)).Count);
    }

    [Fact]
    public async Task Theme_is_exported_in_the_format_of_onair_desk()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        await admin.PutAsync("/api/settings/station", Identity());
        await admin.PutAsync("/api/settings/theme", Theme());

        var response = await admin.GetAsync("/api/settings/theme/export");

        Assert.Equal("theme.json", response.Content.Headers.ContentDisposition?.FileNameStar);
        using var file = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token));
        Assert.Equal(["name", "colors"], file.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal("#1E66F5", file.RootElement.GetProperty("colors").GetProperty("primary").GetString());
    }

    [Fact]
    public async Task Imported_theme_is_previewed_and_not_saved()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();

        var response = await admin.PostAsync(
            "/api/settings/theme/import",
            new { name = "Vichy Radio", colors = new { primary = "#ff8f00", secondary = "#0B0B77" } });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var read = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token));
        var settings = read.RootElement.GetProperty("theme").GetProperty("settings");
        Assert.Equal("#FF8F00", settings.GetProperty("primary").GetString());
        Assert.False(read.RootElement.GetProperty("ignoredColors").GetBoolean());
        Assert.Contains("--color-primary: #FA7168;", await CssAsync(host.Client()));

        await AssertRefusedAsync(
            await admin.PostAsync("/api/settings/theme/import", new { name = "x" }), "invalid_theme");
        await AssertRefusedAsync(
            await admin.PostAsync("/api/settings/theme/import", new { name = new string('a', 5000) }),
            "invalid_theme");
    }

    [Fact]
    public async Task Preview_reports_warnings_and_saves_nothing()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();

        var response = await admin.PostAsync("/api/settings/theme/preview", Theme(primary: "#FFF4A3"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token)).RootElement;
        Assert.Contains("primary_adjusted", body.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()));
        Assert.Contains("--color-primary: #FA7168;", await CssAsync(host.Client()));
        await AssertRefusedAsync(
            await admin.PostAsync("/api/settings/theme/preview", Theme(primary: "red")), "invalid_request");
        await AssertRefusedAsync(
            await admin.PutAsync("/api/settings/theme", Theme(appearance: "neon")), "invalid_request");
    }

    [Fact]
    public async Task Logo_is_served_with_its_tab_icon_then_removed()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        var visitor = host.Client();

        var sent = await UploadAsync(host, admin, "logo-light", Png());

        Assert.Equal(HttpStatusCode.NoContent, sent.StatusCode);
        var branding = await visitor.JsonAsync("/api/branding");
        var logo = await visitor.GetAsync(branding.GetProperty("logoLight").GetString()!);
        Assert.Equal("image/png", logo.Content.Headers.ContentType!.MediaType);
        Assert.StartsWith("/api/branding/icon?v=", branding.GetProperty("icon").GetString());
        Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync("/api/branding/icon")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync("/api/settings/images/logo-light")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync("/api/branding/logo-light")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync("/api/branding/icon")).StatusCode);
        Assert.Single(await LogAsync(admin, AuditActions.StationLogoChanged));
        Assert.Single(await LogAsync(admin, AuditActions.StationLogoRemoved));
    }

    [Fact]
    public async Task Hostile_or_oversized_images_are_refused()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();

        await AssertRefusedAsync(
            await UploadAsync(host, admin, "logo-dark", "<svg xmlns='x'/>"u8.ToArray()), "invalid_image");
        await AssertRefusedAsync(
            await UploadAsync(host, admin, "logo-dark", new byte[2 * 1024 * 1024 + 1]), "image_too_large");
        Assert.Equal(HttpStatusCode.NotFound, (await UploadAsync(host, admin, "icon_auto", Png())).StatusCode);
        await host.WithDbAsync(async db => Assert.Empty(await db.StationAssets.ToListAsync(Token)));
    }

    [Fact]
    public async Task Upload_without_the_csrf_token_is_refused()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        admin.Csrf = null;

        await AssertRefusedAsync(await UploadAsync(host, admin, "logo-light", Png()), "csrf_failed",
            HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Without_a_station_the_site_keeps_its_default_look()
    {
        await using var host = await PortalHost.StartAsync(withStation: false);

        Assert.Equal("AzuraPortail", (await host.Client().JsonAsync("/api/branding")).GetProperty("name").GetString());
        Assert.Contains("--color-primary: #FA7168;", await CssAsync(host.Client()));
    }

    [Fact]
    public async Task Style_sheet_is_served_even_without_a_database()
    {
        await using var factory = new PortalFactory("Host=127.0.0.1;Port=1;Username=nobody");

        var response = await factory.CreateClient().GetAsync("/api/theme.css", Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/css", response.Content.Headers.ContentType!.MediaType);
    }

    private static byte[] Png()
    {
        using var bitmap = new SKBitmap(120, 40);
        bitmap.Erase(SKColors.SteelBlue);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static async Task<HttpResponseMessage> UploadAsync(
        PortalHost host, PortalClient admin, string kind, byte[] file)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, $"/api/settings/images/{kind}")
        {
            Content = new ByteArrayContent(file),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        request.Headers.Add("Cookie", admin.Cookie);
        if (admin.Csrf is not null)
        {
            request.Headers.Add(SessionAuthentication.CsrfHeader, admin.Csrf);
        }

        return await host.Server.CreateClient().SendAsync(request, Token);
    }

    private static async Task<string> CssAsync(PortalClient client)
    {
        var response = await client.GetAsync("/api/theme.css");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(Token);
    }

    private static async Task<List<JsonElement>> LogAsync(PortalClient admin, string action) =>
        [.. (await admin.JsonAsync($"/api/audit?action={action}")).GetProperty("entries").EnumerateArray()];

    private static async Task AssertRefusedAsync(
        HttpResponseMessage response, string code, HttpStatusCode status = HttpStatusCode.BadRequest)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, await PortalClient.CodeAsync(response));
    }
}
