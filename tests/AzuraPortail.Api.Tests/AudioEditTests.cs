using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Audit;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Api.Tests;

/// <summary>CHR-08, sur de vrais sons découpés par FFmpeg.</summary>
public sealed class AudioEditTests
{
    /// <summary>Trois notes de 2 s : 300 Hz, 1 kHz, 3 kHz. On entend laquelle manque.</summary>
    private const string Notes = "aevalsrc='0.1*sin(2*PI*t*if(lt(t,2),300,if(lt(t,4),1000,3000)))':d=6:s=44100";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Edit_removes_the_passage_and_leaves_the_original_alone()
    {
        await using var host = await PortalHost.StartAsync();
        var file = await SoundAsync(Notes);
        var (client, _, id) = await DepositAsync(host, file);
        var retained = (await SingleAsync(client)).GetProperty("versionId").GetGuid();

        var asked = await client.PostAsync($"/api/sounds/{id}/edit", Edit(500, 5750, (1900, 4100)));

        Assert.Equal(HttpStatusCode.Accepted, asked.StatusCode);
        var waiting = await SingleAsync(client);
        // Toujours diffusable pendant le rendu.
        Assert.Equal(("ready", "rendering"), (waiting.GetProperty("status").GetString(), StatusOf(waiting)));
        var again = await client.PostAsync($"/api/sounds/{id}/edit", Edit(100, 5000));
        Assert.Equal("audio_edit_running", await PortalClient.CodeAsync(again));
        await host.RunJobsAsync();

        var sound = await SingleAsync(client);
        Assert.Null(StatusOf(sound));
        Assert.Equal(retained, sound.GetProperty("versionId").GetGuid());
        var edit = EditOf(sound);
        Assert.InRange(edit.GetProperty("durationMs").GetInt32(), 3049, 3051);
        Assert.InRange(edit.GetProperty("lufs").GetDouble(), -16.5, -15.5);
        var points = edit.GetProperty("edit");
        Assert.Equal((500, 5750, 1900), (points.GetProperty("startMs").GetInt32(), points.GetProperty("endMs").GetInt32(),
            points.GetProperty("cuts")[0].GetProperty("startMs").GetInt32()));
        Assert.Equal(HttpStatusCode.OK,
            (await client.GetAsync($"/api/sounds/{id}/preview?version={edit.GetProperty("id").GetGuid()}")).StatusCode);
        await host.WithDbAsync(async db =>
        {
            var storage = host.Services.GetRequiredService<AudioStorage>();
            var versions = await db.AudioVersions.OrderBy(v => v.Number).ToListAsync(Token);
            Assert.Equal(file, await File.ReadAllBytesAsync(storage.SourcePath(versions[0]), Token));
            var output = storage.SourcePath(versions[^1]);
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(output, Token))),
                versions[^1].Sha256);
            Assert.True(await LevelAsync(output, 300) > -30);
            Assert.True(await LevelAsync(output, 3000) > -30);
            Assert.True(await LevelAsync(output, 1000) < -45);
            Assert.Equal(1, await db.AuditEntries.CountAsync(e => e.Action == AuditActions.AudioEdited, Token));
        });
    }

    [Fact]
    public async Task Fades_rise_and_fall_and_chosen_silences_stay()
    {
        await using var host = await PortalHost.StartAsync();
        var (client, _, id) = await DepositAsync(
            host, await SoundAsync("sine=f=440:d=6,adelay=1000:all=1,apad=pad_dur=1"));

        await client.PostAsync($"/api/sounds/{id}/edit", Edit(400, 6500, fadeIn: 2600, fadeOut: 2000));
        await host.RunJobsAsync();

        var edit = EditOf(await SingleAsync(client));
        Assert.InRange(edit.GetProperty("durationMs").GetInt32(), 6099, 6101);
        // Le blanc de 0,6 s laissé au début n'est pas raccourci.
        Assert.InRange(edit.GetProperty("leadingSilenceMs").GetInt32(), 590, 650);
        var peaks = edit.GetProperty("peaks").GetBytesFromBase64();
        var middle = peaks[peaks.Length * 55 / 100];
        Assert.InRange(peaks[peaks.Length * 21 / 100], middle * 0.35, middle * 0.65);
        Assert.InRange(peaks[peaks.Length * 84 / 100], middle * 0.35, middle * 0.65);
    }

    [Fact]
    public async Task Next_edit_replaces_one_never_chosen_and_keeps_a_chosen_one()
    {
        await using var host = await PortalHost.StartAsync();
        var (client, _, id) = await DepositAsync(host, await SoundAsync(Notes));

        var first = await RenderAsync(host, client, id, Edit(100, 5000));
        var second = await RenderAsync(host, client, id, Edit(200, 5000));

        Assert.DoesNotContain(await VersionsAsync(client), v => v == first);
        await host.WithDbAsync(async db => Assert.Equal(
            await db.AudioVersions.Where(v => v.Number > 1).Select(v => v.FileId).ToListAsync(Token) is var files ? files.Select(f => $"{f:N}.flac").Order() : [],
            Directory.EnumerateFiles(Path.Combine(host.AudioPath, "corrected")).Select(Path.GetFileName).Order()));
        Assert.Equal(HttpStatusCode.NoContent,
            (await client.PutAsync($"/api/sounds/{id}/version", new { versionId = second })).StatusCode);
        Assert.InRange((await SingleAsync(client)).GetProperty("durationMs").GetInt32(), 4799, 4801);

        // Revenue à l'original, elle a tout de même pu partir à l'antenne : elle reste.
        var original = (await VersionsAsync(client))[0];
        await client.PutAsync($"/api/sounds/{id}/version", new { versionId = original });
        var third = await RenderAsync(host, client, id, Edit(300, 5000));
        var versions = await VersionsAsync(client);
        Assert.Contains(second, versions);
        Assert.Contains(third, versions);
    }

    [Fact]
    public async Task Only_who_may_change_the_sound_may_edit_it()
    {
        await using var host = await PortalHost.StartAsync();
        var (author, show, id) = await DepositAsync(host, await SoundAsync(Notes));
        var other = await host.AddShowAsync("Nocturne");
        await host.AddUserAsync("collegue@example.test", otp: false, new Grant(Role.Contributor, show));
        await host.AddUserAsync("ailleurs@example.test", otp: false, new Grant(Role.Host, other));
        await host.AddUserAsync("animation@example.test", otp: false, new Grant(Role.Host, show));
        await host.AddUserAsync("resp@example.test", otp: true, new Grant(Role.StationManager, null));
        var cases = new (PortalClient Client, HttpStatusCode Edit, HttpStatusCode Peaks)[]
        {
            (host.Client(), HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized),
            (await host.SignInAsync("collegue@example.test"), HttpStatusCode.NotFound, HttpStatusCode.NotFound),
            (await host.SignInAsync("ailleurs@example.test"), HttpStatusCode.NotFound, HttpStatusCode.NotFound),
            (await host.SignInAsync("animation@example.test"), HttpStatusCode.Forbidden, HttpStatusCode.Forbidden),
            (await host.SignInAsync("resp@example.test"), HttpStatusCode.Accepted, HttpStatusCode.OK),
        };

        foreach (var (client, edit, peaks) in cases)
        {
            Assert.Equal(peaks, (await client.GetAsync($"/api/sounds/{id}/peaks")).StatusCode);
            Assert.Equal(edit, (await client.PostAsync($"/api/sounds/{id}/edit", Edit(100, 5000))).StatusCode);
        }

        await host.RunJobsAsync();
        foreach (var wrong in new[] { Edit(0, 6000), Edit(0, 9000), Edit(0, 6000, (3000, 2000)) })
        {
            var refused = await author.PostAsync($"/api/sounds/{id}/edit", wrong);
            Assert.Equal("audio_edit_invalid", await PortalClient.CodeAsync(refused));
        }

        Assert.Null(StatusOf(await SingleAsync(author)));
    }

    [Fact]
    public async Task Approved_segment_only_changes_when_the_edit_is_chosen()
    {
        await using var host = await PortalHost.StartAsync();
        var (author, show, id) = await DepositAsync(host, await SoundAsync(Notes));
        await host.AddUserAsync("resp@example.test", otp: true, new Grant(Role.StationManager, null));
        var manager = await host.SignInAsync("resp@example.test");
        await author.PostAsync("/api/segments",
            new { showId = show, soundId = id, date = "2026-06-11", time = "07:30:00" });
        var segment = Assert.Single((await author.JsonAsync("/api/segments")).EnumerateArray());
        await manager.PostAsync($"/api/segments/{segment.GetProperty("id").GetGuid()}/approve",
            new { versionId = segment.GetProperty("versionId").GetGuid() });

        await author.PostAsync($"/api/sounds/{id}/edit", Edit(100, 5000));
        await RunAsync(host, EditAudio.Type);

        Assert.Equal("approved", await SegmentStatusAsync(author));
        await author.PutAsync($"/api/sounds/{id}/version",
            new { versionId = EditOf(await SingleAsync(author)).GetProperty("id").GetGuid() });
        Assert.Equal("submitted", await SegmentStatusAsync(author));
    }

    [Fact]
    public async Task Failed_edit_is_shown_and_can_be_asked_again()
    {
        await using var host = await PortalHost.StartAsync();
        var (client, _, id) = await DepositAsync(host, await SoundAsync(Notes));
        var original = Directory.EnumerateFiles(Path.Combine(host.AudioPath, "originals")).Single();
        var saved = await File.ReadAllBytesAsync(original, Token);
        await File.WriteAllTextAsync(original, "abîmé", Token);
        await client.PostAsync($"/api/sounds/{id}/edit", Edit(100, 5000));

        await host.RunJobsAsync();
        Assert.Equal("rendering", StatusOf(await SingleAsync(client)));
        host.Time.Now += TimeSpan.FromMinutes(1);
        await host.RunJobsAsync();

        var failed = await SingleAsync(client);
        Assert.Equal(("ready", "failed"), (failed.GetProperty("status").GetString(), StatusOf(failed)));
        Assert.Empty(Directory.EnumerateFiles(host.AudioPath, "*.part", SearchOption.AllDirectories));
        await File.WriteAllBytesAsync(original, saved, Token);
        await RenderAsync(host, client, id, Edit(100, 5000));
        Assert.Null(StatusOf(await SingleAsync(client)));
    }

    [Fact]
    public async Task Edit_left_by_a_lost_worker_is_released_at_night()
    {
        await using var host = await PortalHost.StartAsync();
        var (client, _, _) = await DepositAsync(host, await SoundAsync(Notes));
        await host.WithDbAsync(db => db.AudioAssets.ExecuteUpdateAsync(
            set => set.SetProperty(a => a.EditStatus, AudioEditStatus.Rendering), Token));

        await using var scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredKeyedService<IJobHandler>(AudioMaintenance.Type)
            .HandleAsync(null!, Token);

        Assert.Equal("failed", StatusOf(await SingleAsync(client)));
    }

    [Fact]
    public async Task Fine_waveform_is_there_or_rebuilt()
    {
        await using var host = await PortalHost.StartAsync();
        // Une fréquence qui ne se divise pas en 50 fenêtres justes : 6 s font tout de même 300 crêtes.
        var (client, _, id) = await DepositAsync(host, await SoundAsync(Notes, "-ar", "11025"));

        var peaks = await (await client.GetAsync($"/api/sounds/{id}/peaks")).Content.ReadAsByteArrayAsync(Token);
        Assert.Equal(300, peaks.Length);
        File.Delete(Directory.EnumerateFiles(Path.Combine(host.AudioPath, "peaks")).Single());

        // Son déposé avant la découpe.
        Assert.Equal(HttpStatusCode.Accepted, (await client.GetAsync($"/api/sounds/{id}/peaks")).StatusCode);
        await host.RunJobsAsync();
        var rebuilt = await client.GetAsync($"/api/sounds/{id}/peaks");
        Assert.Equal(HttpStatusCode.OK, rebuilt.StatusCode);
        Assert.InRange((await rebuilt.Content.ReadAsByteArrayAsync(Token)).Length, 299, 301);
    }

    [Fact]
    public async Task Jingle_is_edited_by_who_manages_the_screens()
    {
        await using var host = await PortalHost.StartAsync();
        await host.AddUserAsync("resp@example.test", otp: true, new Grant(Role.StationManager, null));
        await host.AddUserAsync("commerce@example.test", otp: true, new Grant(Role.Sales, null));
        var manager = await host.SignInAsync("resp@example.test");
        var sales = await host.SignInAsync("commerce@example.test");
        var id = await UploadAsync(manager, await SoundAsync(Notes), new { jingle = true });
        await host.RunJobsAsync();

        Assert.Equal(HttpStatusCode.Forbidden,
            (await sales.PostAsync($"/api/jingles/{id}/edit", Edit(100, 5000))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync($"/api/jingles/{id}/peaks")).StatusCode);
        // Un jingle n'est pas un son d'émission.
        Assert.Equal(HttpStatusCode.NotFound,
            (await manager.PostAsync($"/api/sounds/{id}/edit", Edit(100, 5000))).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted,
            (await manager.PostAsync($"/api/jingles/{id}/edit", Edit(100, 5000))).StatusCode);
        await host.RunJobsAsync();

        var jingle = Assert.Single((await manager.JsonAsync("/api/jingles")).EnumerateArray());
        Assert.InRange(EditOf(jingle).GetProperty("durationMs").GetInt32(), 4899, 4901);
    }

    [Fact]
    public async Task Approved_spot_waits_for_the_edit_to_be_chosen()
    {
        await using var host = await PortalHost.StartAsync();
        await host.AddUserAsync("resp@example.test", otp: true, new Grant(Role.StationManager, null));
        await host.AddUserAsync("commerce@example.test", otp: true, new Grant(Role.Sales, null));
        var manager = await host.SignInAsync("resp@example.test");
        var sales = await host.SignInAsync("commerce@example.test");
        var advertiser = await IdAsync(await sales.PostAsync("/api/advertisers", new { name = "Garage", sector = "other" }));
        var campaign = await IdAsync(await sales.PostAsync("/api/campaigns", new
        {
            advertiserId = advertiser,
            name = "Été",
            startDate = "2026-06-15",
            endDate = "2026-06-30",
            plannedAirings = 10,
            priority = 3,
            windows = new[] { new { days = new[] { "monday" }, start = "07:00", end = "09:00" } },
        }));
        await UploadAsync(sales, await SoundAsync(Notes), new { campaignId = campaign });
        await host.RunJobsAsync();
        async Task<JsonElement> SpotAsync() =>
            Assert.Single((await sales.JsonAsync($"/api/campaigns/{campaign}")).GetProperty("spots").EnumerateArray());
        var spot = await SpotAsync();
        var path = $"/api/campaigns/{campaign}/spots/{spot.GetProperty("id").GetGuid()}";
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PostAsync($"{path}/approve",
            new { versionId = spot.GetProperty("versionId").GetGuid() })).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsync($"{path}/edit", Edit(100, 5000))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await sales.GetAsync($"{path}/peaks")).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await sales.PostAsync($"{path}/edit", Edit(100, 5000))).StatusCode);
        await RunAsync(host, EditAudio.Type);

        var edited = await SpotAsync();
        Assert.Equal("approved", edited.GetProperty("status").GetString());
        await sales.PutAsync($"{path}/version", new { versionId = EditOf(edited).GetProperty("id").GetGuid() });
        Assert.Equal("pending", (await SpotAsync()).GetProperty("status").GetString());
    }

    private static object Edit(int start, int end, (int Start, int End)? cut = null, int fadeIn = 0, int fadeOut = 0) =>
        new
        {
            startMs = start,
            endMs = end,
            cuts = cut is { } c ? new[] { new { startMs = c.Start, endMs = c.End } } : [],
            fadeInMs = fadeIn,
            fadeOutMs = fadeOut,
        };

    private static async Task<Guid> RenderAsync(PortalHost host, PortalClient client, Guid id, object edit)
    {
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsync($"/api/sounds/{id}/edit", edit)).StatusCode);
        await host.RunJobsAsync();
        return EditOf(await SingleAsync(client)).GetProperty("id").GetGuid();
    }

    /// <summary>Un seul genre de travail : ceux de la diffusion voudraient un AzuraCast.</summary>
    private static async Task RunAsync(PortalHost host, string type)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();
        var job = await db.Jobs.AsNoTracking().SingleAsync(j => j.Type == type, Token);
        await scope.ServiceProvider.GetRequiredKeyedService<IJobHandler>(type).HandleAsync(job, Token);
    }

    private static async Task<(PortalClient Client, Guid Show, Guid Id)> DepositAsync(PortalHost host, byte[] file)
    {
        var show = await host.AddShowAsync("Météo");
        await host.AddUserAsync("chronique@example.test", otp: false, new Grant(Role.Contributor, show));
        var client = await host.SignInAsync("chronique@example.test");
        var id = await AudioTests.DepositAsync(client, show, "son.wav", file);
        await host.RunJobsAsync();
        return (client, show, id);
    }

    private static async Task<Guid> UploadAsync(PortalClient client, byte[] file, object target)
    {
        var body = JsonSerializer.SerializeToNode(target)!.AsObject();
        body["fileName"] = "son.wav";
        body["size"] = file.Length;
        body["fingerprint"] = Hash(file);
        var upload = await IdAsync(await client.PostAsync("/api/uploads", body));
        await client.PutBytesAsync($"/api/uploads/{upload}?offset=0", file, Hash(file));
        return await IdAsync(await client.PostAsync($"/api/uploads/{upload}/complete"));
    }

    private static async Task<Guid> IdAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Token);
        Assert.True(response.IsSuccessStatusCode, text);
        return JsonDocument.Parse(text).RootElement.GetProperty("id").GetGuid();
    }

    private static string Hash(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    private static async Task<JsonElement> SingleAsync(PortalClient client) =>
        (await client.JsonAsync("/api/sounds")).EnumerateArray().Single();

    private static async Task<List<Guid>> VersionsAsync(PortalClient client) =>
        [.. (await SingleAsync(client)).GetProperty("versions").EnumerateArray().Select(v => v.GetProperty("id").GetGuid())];

    private static async Task<string?> SegmentStatusAsync(PortalClient client) =>
        Assert.Single((await client.JsonAsync("/api/segments")).EnumerateArray()).GetProperty("status").GetString();

    private static string? StatusOf(JsonElement sound) => sound.GetProperty("editStatus").GetString();

    private static JsonElement EditOf(JsonElement sound) =>
        sound.GetProperty("versions").EnumerateArray().Last(v => v.GetProperty("origin").GetString() == "edit");

    /// <summary>Niveau moyen autour d'une fréquence, en dB.</summary>
    private static async Task<double> LevelAsync(string path, int frequency)
    {
        using var process = Process.Start(new ProcessStartInfo("ffmpeg",
            ["-hide_banner", "-nostats", "-i", path, "-af",
                $"bandpass=f={frequency}:w=50,bandpass=f={frequency}:w=50,volumedetect", "-f", "null", "-"])
        {
            RedirectStandardError = true,
        })!;
        var messages = await process.StandardError.ReadToEndAsync(Token);
        await process.WaitForExitAsync(Token);
        var line = messages.Split('\n').Single(l => l.Contains("mean_volume:", StringComparison.Ordinal));
        return double.Parse(line.Split("mean_volume:")[1].Replace("dB", "", StringComparison.Ordinal).Trim(),
            CultureInfo.InvariantCulture);
    }

    private static async Task<byte[]> SoundAsync(string graph, params string[] options)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.wav");
        using var process = Process.Start(
            "ffmpeg", ["-v", "error", "-f", "lavfi", "-i", graph, "-ac", "2", .. options, path]);
        await process.WaitForExitAsync(Token);
        Assert.Equal(0, process.ExitCode);
        try
        {
            return await File.ReadAllBytesAsync(path, Token);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
