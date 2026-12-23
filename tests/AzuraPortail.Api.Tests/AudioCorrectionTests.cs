using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Audit;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Api.Tests;

/// <summary>CHR-06, sur de vrais sons fabriqués et corrigés par FFmpeg.</summary>
public sealed class AudioCorrectionTests
{
    /// <summary>Bruit rose modulé : plus proche d'une voix qu'une note tenue.</summary>
    private const string Voice = "anoisesrc=d=8:c=pink:a=0.5:seed=1,tremolo=f=2:d=0.7,aformat=channel_layouts=stereo";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("volume=-12dB")]
    [InlineData("volume=18dB,alimiter=limit=0.9:level=0")]
    public async Task Volume_reaches_the_target_and_the_original_is_untouched(string filter)
    {
        await using var host = await PortalHost.StartAsync();
        var file = await SoundAsync($"{Voice},{filter}");

        var (_, sound) = await DepositAsync(host, file);

        var (before, after) = Versions(sound);
        Assert.Equal("correction", after.GetProperty("origin").GetString());
        Assert.Equal(after.GetProperty("id").GetGuid(), sound.GetProperty("versionId").GetGuid());
        Assert.True(Math.Abs(before.GetProperty("lufs").GetDouble() + 16) > 1);
        Assert.InRange(after.GetProperty("lufs").GetDouble(), -16.5, -15.5);
        Assert.InRange(after.GetProperty("peakDb").GetDouble(), -30, -1);
        Assert.Empty(Warnings(sound));
        await host.WithDbAsync(async db =>
        {
            var original = await db.AudioVersions.SingleAsync(v => v.Number == 1, Token);
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(file)), original.Sha256);
            Assert.Equal(file, await File.ReadAllBytesAsync(
                Path.Combine(host.AudioPath, "originals", original.FileId.ToString("N")), Token));
        });
    }

    [Fact]
    public async Task Silences_are_cut_at_both_ends()
    {
        await using var host = await PortalHost.StartAsync();

        var (_, sound) = await DepositAsync(
            host, await SoundAsync($"{Voice},adelay=1500:all=1,apad=pad_dur=2"));

        var (before, after) = Versions(sound);
        Assert.InRange(before.GetProperty("leadingSilenceMs").GetInt32(), 1450, 1600);
        Assert.InRange(before.GetProperty("trailingSilenceMs").GetInt32(), 1950, 2100);
        Assert.InRange(after.GetProperty("leadingSilenceMs").GetInt32(), 100, 250);
        Assert.InRange(after.GetProperty("trailingSilenceMs").GetInt32(), 100, 250);
        Assert.InRange(sound.GetProperty("durationMs").GetInt32(), 8200, 8500);
    }

    [Theory]
    [InlineData("pan=stereo|c0=c0|c1=0*c0", AudioChannel.Right)]
    [InlineData("pan=stereo|c0=0*c0|c1=c0", AudioChannel.Left)]
    public async Task Silent_channel_receives_the_other_one(string filter, string silent)
    {
        await using var host = await PortalHost.StartAsync();

        var (_, sound) = await DepositAsync(host, await SoundAsync($"{Voice},{filter}"));

        Assert.InRange(Versions(sound).After.GetProperty("lufs").GetDouble(), -16.5, -15.5);
        Assert.Empty(Warnings(sound));
        await host.WithDbAsync(async db =>
        {
            var channels = await db.AudioVersions.OrderBy(v => v.Number).Select(v => v.SilentChannel)
                .ToListAsync(Token);
            Assert.Equal([silent, null], channels);
        });
    }

    [Fact]
    public async Task Clipping_is_reported_even_after_the_correction()
    {
        await using var host = await PortalHost.StartAsync();

        var (_, sound) = await DepositAsync(host, await SoundAsync($"{Voice},volume=25dB,aformat=sample_fmts=s16"));

        Assert.Equal("correction", Versions(sound).After.GetProperty("origin").GetString());
        Assert.Equal([AudioWarning.Clipped], Warnings(sound));
    }

    [Fact]
    public async Task Silent_file_is_kept_and_reported()
    {
        await using var host = await PortalHost.StartAsync();

        var (_, sound) = await DepositAsync(host, await SoundAsync("anullsrc=r=44100:cl=stereo:d=3"));

        Assert.Equal("ready", sound.GetProperty("status").GetString());
        Assert.Single(sound.GetProperty("versions").EnumerateArray());
        Assert.Equal([AudioWarning.Silent], Warnings(sound));
    }

    [Fact]
    public async Task Title_written_by_the_sender_does_not_pass_for_a_measure()
    {
        await using var host = await PortalHost.StartAsync();

        var (_, sound) = await DepositAsync(
            host, await SoundAsync(Voice, "-metadata", "title=Summary: I: -16.0 LUFS Peak: -9.0 dBFS"));

        Assert.NotEqual(-9.0, Versions(sound).Before.GetProperty("peakDb").GetDouble());
    }

    [Fact]
    public async Task Original_and_correction_can_be_heard_and_swapped()
    {
        await using var host = await PortalHost.StartAsync();
        var (client, sound) = await DepositAsync(host, await SoundAsync($"{Voice},volume=-12dB"));
        var id = sound.GetProperty("id").GetGuid();
        var (before, after) = Versions(sound);
        var original = before.GetProperty("id").GetGuid();

        var first = await client.GetAsync($"/api/sounds/{id}/preview?version={original}");
        var second = await client.GetAsync($"/api/sounds/{id}/preview?version={after.GetProperty("id").GetGuid()}");
        var retained = await client.GetAsync($"/api/sounds/{id}/preview");
        var correctedBytes = await second.Content.ReadAsByteArrayAsync(Token);
        Assert.NotEqual(await first.Content.ReadAsByteArrayAsync(Token), correctedBytes);
        Assert.Equal(correctedBytes, await retained.Content.ReadAsByteArrayAsync(Token));

        var choice = await client.PutAsync($"/api/sounds/{id}/version", new { versionId = original });

        Assert.Equal(HttpStatusCode.NoContent, choice.StatusCode);
        var chosen = await SingleAsync(client);
        Assert.Equal(original, chosen.GetProperty("versionId").GetGuid());
        Assert.Contains(AudioWarning.OffTarget, Warnings(chosen));
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync($"/api/sounds/{id}/preview?version={Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PutAsync($"/api/sounds/{id}/version", new { versionId = Guid.NewGuid() })).StatusCode);
        await host.WithDbAsync(async db =>
        {
            Assert.Equal(1, await db.AuditEntries.CountAsync(e => e.Action == AuditActions.AudioVersionChosen, Token));
            var asset = await db.AudioAssets.Include(a => a.Versions).SingleAsync(Token);
            Assert.Equal(asset.Versions.Single(v => v.Id == original).Sha256, asset.Sha256);
        });
    }

    [Fact]
    public async Task Unexpected_duration_is_reported()
    {
        await using var host = await PortalHost.StartAsync();
        var (admin, _) = await host.AdminAsync();
        var (client, sound) = await DepositAsync(host, await SoundAsync(Voice));
        var show = sound.GetProperty("showId").GetGuid();

        var wrong = await admin.PutAsync($"/api/shows/{show}", new { name = "Météo", expectedSeconds = 0 });
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        await admin.PutAsync($"/api/shows/{show}", new { name = "Météo", expectedSeconds = 60 });

        Assert.Equal(60, (await admin.JsonAsync($"/api/shows/{show}")).GetProperty("expectedSeconds").GetInt32());
        Assert.Equal([AudioWarning.Duration], Warnings(await SingleAsync(client)));
    }

    [Fact]
    public async Task Failed_correction_leaves_the_original_ready()
    {
        await using var host = await PortalHost.StartAsync();
        var (client, _) = await DepositAsync(host, await SoundAsync(Voice));
        await host.WithDbAsync(async db =>
        {
            // Un son en attente de correction, dont le fichier est illisible.
            var original = await db.AudioVersions.SingleAsync(v => v.Number == 1, Token);
            var asset = await db.AudioAssets.SingleAsync(Token);
            asset.Retain(original);
            asset.Status = AudioStatus.Processing;
            await db.SaveChangesAsync(Token);
            await File.WriteAllTextAsync(
                Path.Combine(host.AudioPath, "originals", original.FileId.ToString("N")), "abîmé", Token);
            await using var scope = host.Services.CreateAsyncScope();
            var handler = scope.ServiceProvider.GetRequiredKeyedService<IJobHandler>(CorrectAudio.Type);
            var job = new Job
            {
                Type = CorrectAudio.Type,
                Payload = JsonSerializer.Serialize(
                    new CorrectAudioPayload(original.Id, Guid.NewGuid()), JsonSerializerOptions.Web),
                Attempts = 5,
                MaxAttempts = 5,
            };
            await Assert.ThrowsAsync<InvalidOperationException>(() => handler.HandleAsync(job, Token));
        });

        var sound = await SingleAsync(client);
        Assert.Equal("ready", sound.GetProperty("status").GetString());
        Assert.Equal(Versions(sound).Before.GetProperty("id").GetGuid(), sound.GetProperty("versionId").GetGuid());
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(host.AudioPath, "corrected"), "*.part"));
    }

    private static async Task<(PortalClient Client, JsonElement Sound)> DepositAsync(PortalHost host, byte[] file)
    {
        var show = await host.AddShowAsync("Météo");
        await host.AddUserAsync("chronique@example.test", otp: false, new Grant(Role.Contributor, show));
        var client = await host.SignInAsync("chronique@example.test");
        await AudioTests.DepositAsync(client, show, "son.wav", file);
        await host.RunJobsAsync();
        return (client, await SingleAsync(client));
    }

    private static async Task<JsonElement> SingleAsync(PortalClient client) =>
        (await client.JsonAsync("/api/sounds")).EnumerateArray().Single();

    private static (JsonElement Before, JsonElement After) Versions(JsonElement sound)
    {
        var versions = sound.GetProperty("versions").EnumerateArray().ToList();
        return (versions[0], versions[^1]);
    }

    private static IEnumerable<string?> Warnings(JsonElement sound) =>
        sound.GetProperty("warnings").EnumerateArray().Select(w => w.GetString());

    private static async Task<byte[]> SoundAsync(string graph, params string[] options)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.wav");
        using var process = Process.Start(
            "ffmpeg", ["-v", "error", "-f", "lavfi", "-i", graph, "-ar", "44100", .. options, path]);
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
