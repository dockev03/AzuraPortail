using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Playout;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace AzuraPortail.Api.Tests;

public sealed class AudioTests
{
    private const int Chunk = AudioRules.ChunkBytes;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("mp3", "mp3")]
    [InlineData("wav", "wav")]
    [InlineData("flac", "flac")]
    [InlineData("aac", "aac")]
    [InlineData("ogg", "ogg")]
    public async Task Each_accepted_format_gets_a_waveform_and_a_preview(string extension, string format)
    {
        await using var host = await PortalHost.StartAsync();
        var (client, show) = await ContributorAsync(host);

        var id = await DepositAsync(client, show, $"Météo du matin.{extension}", await ToneAsync(extension, seconds: 2));
        await host.RunJobsAsync();

        var sound = await SoundAsync(client, id);
        Assert.Equal("ready", sound.GetProperty("status").GetString());
        Assert.Equal("Météo du matin", sound.GetProperty("title").GetString());
        Assert.InRange(sound.GetProperty("durationMs").GetInt32(), 1900, 2200);
        var version = sound.GetProperty("versions").EnumerateArray().First();
        Assert.Contains(version.GetProperty("peaks").GetBytesFromBase64(), peak => peak > 0);
        var preview = await client.GetAsync($"/api/sounds/{id}/preview");
        Assert.Equal("audio/mpeg", preview.Content.Headers.ContentType?.MediaType);
        await host.WithDbAsync(async db => Assert.Equal(format, (await db.AudioVersions.SingleAsync(v => v.Number == 1, Token)).Format));
    }

    [Theory]
    [InlineData("webm", "libopus", false)]
    [InlineData("ogg", "libopus", false)]
    [InlineData("mp4", "aac", false)]
    // Onglet fermé en cours de prise : la fin du fichier manque.
    [InlineData("webm", "libopus", true)]
    [InlineData("mp4", "aac", true)]
    public async Task Browser_take_is_converted_to_flac(string extension, string codec, bool cut)
    {
        await using var host = await PortalHost.StartAsync();
        var (client, show) = await ContributorAsync(host);
        var take = await TakeAsync(extension, codec, seconds: 4);
        if (cut)
        {
            take = take[..(take.Length * 3 / 4)];
        }

        var id = await DepositAsync(client, show, $"Prise.{extension}", take, recording: true);
        await host.RunJobsAsync();

        var sound = await SoundAsync(client, id);
        Assert.Equal("ready", sound.GetProperty("status").GetString());
        Assert.InRange(sound.GetProperty("durationMs").GetInt32(), cut ? 1500 : 3900, 4200);
        await host.WithDbAsync(async db =>
        {
            var version = await db.AudioVersions.SingleAsync(v => v.Number == 1, Token);
            Assert.Equal("flac", version.Format);
            Assert.Equal(AudioOrigin.Recording, version.Origin);
            var stored = await File.ReadAllBytesAsync(
                host.Services.GetRequiredService<AudioStorage>().OriginalPath(version.FileId), Token);
            Assert.Equal("fLaC"u8.ToArray(), stored[..4]);
            Assert.Equal(stored.Length, version.SizeBytes);
            Assert.Equal(Hash(stored), version.Sha256);
        });
    }

    [Fact]
    public async Task A_take_waits_for_disk_space_without_being_lost()
    {
        var disk = new Disk { Free = long.MaxValue / 2 };
        await using var host = await PortalHost.StartAsync(configure: services => services.AddSingleton<AudioStorage>(
            provider => new SharedDisk(provider.GetRequiredService<IOptions<AudioOptions>>(), disk)));
        var (client, show) = await ContributorAsync(host);
        var take = await TakeAsync("webm", "libopus", seconds: 4);
        var id = await DepositAsync(client, show, "Prise.webm", take, recording: true);
        disk.Free = AudioRules.ReservedDiskBytes + 1000;

        await host.RunJobsAsync();

        Assert.Equal("processing", (await SoundAsync(client, id)).GetProperty("status").GetString());
        var original = Directory.EnumerateFiles(Path.Combine(host.AudioPath, "originals")).Single();
        Assert.Equal(Hash(take), Hash(await File.ReadAllBytesAsync(original, Token)));

        disk.Free = long.MaxValue / 2;
        host.Time.Now += AnalyzeAudio.StorageRetry;
        await host.RunJobsAsync();

        Assert.Equal("ready", (await SoundAsync(client, id)).GetProperty("status").GetString());
    }

    [Theory]
    // Hors d'une prise, ces conteneurs restent refusés (CHR-01).
    [InlineData("webm", "libopus", false, false)]
    // Une vidéo n'est pas une prise.
    [InlineData("mp4", "aac", true, true)]
    public async Task Take_containers_are_only_opened_for_a_take(string extension, string codec, bool video, bool recording)
    {
        await using var host = await PortalHost.StartAsync();
        var (client, show) = await ContributorAsync(host);
        var file = await TakeAsync(extension, codec, seconds: 2, video);

        var id = await DepositAsync(client, show, $"faux.{extension}", file, recording);
        await host.RunJobsAsync();

        var sound = await SoundAsync(client, id);
        Assert.Equal("rejected", sound.GetProperty("status").GetString());
        Assert.Equal("not_audio", sound.GetProperty("rejection").GetString());
    }

    [Fact]
    public async Task Only_a_show_sound_can_be_a_take()
    {
        await using var host = await PortalHost.StartAsync();
        var (client, _) = await ContributorAsync(host);

        var response = await client.PostAsync("/api/uploads", new
        {
            jingle = true,
            recording = true,
            fileName = "a.webm",
            size = 10,
            fingerprint = Hash([1]),
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Interrupted_upload_resumes_where_it_stopped()
    {
        await using var host = await PortalHost.StartAsync();
        var (client, show) = await ContributorAsync(host);
        var file = await ToneAsync("wav", seconds: 100); // Environ 17 Mo : quatre morceaux.
        var first = await StartAsync(client, show, "flash.wav", file);
        var uploadId = first.GetProperty("id").GetGuid();
        for (var offset = 0; offset < 2 * Chunk; offset += Chunk)
        {
            Assert.Equal(HttpStatusCode.OK, (await SendAsync(client, uploadId, file, offset)).StatusCode);
        }

        // Coupure, puis le même fichier est choisi de nouveau.
        var resumed = await StartAsync(client, show, "flash.wav", file);

        Assert.Equal(uploadId, resumed.GetProperty("id").GetGuid());
        Assert.Equal(2 * Chunk, resumed.GetProperty("received").GetInt64());
        var repeated = await SendAsync(client, uploadId, file, 0);
        Assert.Equal("upload_offset", await PortalClient.CodeAsync(repeated));
        var early = await client.PostAsync($"/api/uploads/{uploadId}/complete");
        Assert.Equal("upload_incomplete", await PortalClient.CodeAsync(early));
        for (var offset = 2 * Chunk; offset < file.Length; offset += Chunk)
        {
            Assert.Equal(HttpStatusCode.OK, (await SendAsync(client, uploadId, file, offset)).StatusCode);
        }

        var id = await CompleteAsync(client, uploadId);
        await host.RunJobsAsync();
        Assert.Equal("ready", (await SoundAsync(client, id)).GetProperty("status").GetString());
        await host.WithDbAsync(async db =>
            Assert.Equal(Hash(file), (await db.AudioVersions.SingleAsync(v => v.Number == 1, Token)).Sha256));
    }

    [Fact]
    public async Task Damaged_or_oversized_chunk_is_refused()
    {
        await using var host = await PortalHost.StartAsync();
        var (client, show) = await ContributorAsync(host);
        var file = new byte[100];
        var uploadId = (await StartAsync(client, show, "a.mp3", file)).GetProperty("id").GetGuid();

        var damaged = await client.PutBytesAsync($"/api/uploads/{uploadId}?offset=0", file, Hash([1]));
        var beyond = await client.PutBytesAsync($"/api/uploads/{uploadId}?offset=0", new byte[101], Hash(new byte[101]));
        var huge = await client.PostAsync("/api/uploads",
            new { showId = show, fileName = "a.wav", size = AudioRules.MaxSizeBytes + 1, fingerprint = Hash(file) });

        Assert.Equal("upload_corrupted", await PortalClient.CodeAsync(damaged));
        Assert.Equal(HttpStatusCode.BadRequest, beyond.StatusCode);
        Assert.Equal("audio_too_large", await PortalClient.CodeAsync(huge));
    }

    [Theory]
    [InlineData("texte")]
    [InlineData("image")]
    [InlineData("liste")]
    [InlineData("hasard")]
    public async Task File_that_is_not_audio_is_refused_and_erased(string content)
    {
        await using var host = await PortalHost.StartAsync();
        var (client, show) = await ContributorAsync(host);
        var file = content switch
        {
            "texte" => Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("pas du son\n", 200))),
            "image" => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[500]],
            // Une liste de lecture ferait lire à FFmpeg un autre fichier du serveur.
            "liste" => Encoding.UTF8.GetBytes("#EXTM3U\n#EXTINF:10,\nfile:///etc/passwd\n#EXT-X-ENDLIST\n"),
            _ => RandomNumberGenerator.GetBytes(20_000),
        };

        var id = await DepositAsync(client, show, "faux.mp3", file);
        await host.RunJobsAsync();

        var sound = await SoundAsync(client, id);
        Assert.Equal("rejected", sound.GetProperty("status").GetString());
        Assert.Equal("not_audio", sound.GetProperty("rejection").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/sounds/{id}/preview")).StatusCode);
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(host.AudioPath, "originals")));
    }

    [Fact]
    public async Task Sounds_are_only_reachable_through_the_show()
    {
        await using var host = await PortalHost.StartAsync();
        var (author, show) = await ContributorAsync(host);
        var other = await host.AddShowAsync("Nocturne");
        await host.AddUserAsync("collegue@example.test", otp: false, new Grant(Role.Contributor, show));
        await host.AddUserAsync("ailleurs@example.test", otp: false, new Grant(Role.Host, other));
        await host.AddUserAsync("animation@example.test", otp: false, new Grant(Role.Host, show));
        var colleague = await host.SignInAsync("collegue@example.test");
        var elsewhere = await host.SignInAsync("ailleurs@example.test");
        var presenter = await host.SignInAsync("animation@example.test");
        var file = await ToneAsync("mp3", seconds: 1);
        var pending = (await StartAsync(author, show, "en-cours.mp3", new byte[50])).GetProperty("id").GetGuid();
        var id = await DepositAsync(author, show, "info.mp3", file);
        await host.RunJobsAsync();

        foreach (var stranger in new[] { colleague, elsewhere })
        {
            Assert.Empty((await stranger.JsonAsync("/api/sounds")).EnumerateArray());
            Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/sounds/{id}/preview")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await stranger.DeleteAsync($"/api/sounds/{id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/uploads/{pending}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,
                (await stranger.DeleteAsync($"/api/uploads/{pending}")).StatusCode);
        }

        var refused = await elsewhere.PostAsync("/api/uploads",
            new { showId = show, fileName = "a.mp3", size = 10, fingerprint = Hash([1]) });
        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await presenter.GetAsync($"/api/sounds/{id}/preview")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await presenter.DeleteAsync($"/api/sounds/{id}")).StatusCode);
        var version = new { versionId = (await SoundAsync(author, id)).GetProperty("versionId").GetGuid() };
        Assert.Equal(HttpStatusCode.NotFound, (await elsewhere.PutAsync($"/api/sounds/{id}/version", version)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await presenter.PutAsync($"/api/sounds/{id}/version", version)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client().GetAsync("/api/sounds")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await author.DeleteAsync($"/api/sounds/{id}")).StatusCode);
        Assert.Empty((await author.JsonAsync("/api/sounds")).EnumerateArray());
    }

    [Fact]
    public async Task Inactive_show_takes_no_new_sound()
    {
        await using var host = await PortalHost.StartAsync();
        var (client, show) = await ContributorAsync(host);
        var (admin, _) = await host.AdminAsync();
        await admin.PutAsync($"/api/shows/{show}", new { name = "Météo", kind = "segment", isActive = false });

        var response = await client.PostAsync("/api/uploads",
            new { showId = show, fileName = "a.mp3", size = 10, fingerprint = Hash([1]) });

        Assert.Equal("show_inactive", await PortalClient.CodeAsync(response));
    }

    [Fact]
    public async Task Nightly_task_erases_abandoned_uploads_only()
    {
        await using var host = await PortalHost.StartAsync();
        var (client, show) = await ContributorAsync(host);
        var file = new byte[100];
        var uploadId = (await StartAsync(client, show, "a.mp3", file)).GetProperty("id").GetGuid();
        await SendAsync(client, uploadId, file, 0);

        await RunMaintenanceAsync(host);
        await host.WithDbAsync(async db => Assert.Single(await db.AudioUploads.ToListAsync(Token)));
        host.Time.Now += AudioRules.UploadExpiry + TimeSpan.FromMinutes(1);
        await RunMaintenanceAsync(host);

        await host.WithDbAsync(async db => Assert.Empty(await db.AudioUploads.ToListAsync(Token)));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(host.AudioPath, "originals")));
    }

    [Fact]
    public async Task Plan_media_can_point_to_the_portal_file()
    {
        await using var host = await PortalHost.StartAsync();
        var (client, show) = await ContributorAsync(host);
        await DepositAsync(client, show, "a.mp3", await ToneAsync("mp3", seconds: 1));

        await host.WithDbAsync(async db =>
        {
            var version = await db.AudioVersions.SingleAsync(Token);
            var item = new PlayoutItem
            {
                StationId = await db.Stations.Select(s => s.Id).SingleAsync(Token),
                Source = PlayoutSource.Segment,
                Label = "Météo",
                DueAt = host.Time.Now,
                WindowEnd = host.Time.Now,
                Mode = PlayoutMode.Soft,
                Priority = 1,
            };
            item.Media.Add(new PlayoutItemMedia
            {
                ItemId = item.Id,
                Position = 0,
                MediaRef = "abc",
                Title = "Météo",
                DurationMs = 1000,
                AudioVersionId = version.Id,
            });
            db.PlayoutItems.Add(item);
            await db.SaveChangesAsync(Token);
        });
    }

    [Fact]
    public async Task Uploads_opened_together_cannot_eat_the_reserved_space()
    {
        var disk = new Disk { Free = AudioRules.ReservedDiskBytes + 1_000_000 };
        await using var host = await PortalHost.StartAsync(configure: services =>
            services.AddSingleton<AudioStorage>(p => new SharedDisk(p.GetRequiredService<IOptions<AudioOptions>>(), disk)));
        var (client, show) = await ContributorAsync(host);
        var file = new byte[1_000];
        var upload = (await StartAsync(client, show, "a.mp3", file)).GetProperty("id").GetGuid();

        // La place partie depuis l'ouverture, prise par d'autres envois.
        disk.Free = AudioRules.ReservedDiskBytes + 10;
        var refused = await SendAsync(client, upload, file, 0);

        Assert.Equal(HttpStatusCode.InsufficientStorage, refused.StatusCode);
        Assert.Equal("storage_full", await PortalClient.CodeAsync(refused));
        Assert.Equal(0, (await client.JsonAsync($"/api/uploads/{upload}")).GetProperty("received").GetInt64());
    }

    [Fact]
    public async Task A_late_chunk_does_not_change_a_closed_upload()
    {
        await using var host = await PortalHost.StartAsync();
        var (client, show) = await ContributorAsync(host);
        var file = await ToneAsync("wav", seconds: 2);
        var upload = (await StartAsync(client, show, "flash.wav", file)).GetProperty("id").GetGuid();
        var other = new byte[file.Length];
        using var held = new HeldContent(other);
        var late = client.SendAsync(HttpMethod.Put, $"/api/uploads/{upload}?offset=0", held, Hash(other));
        await held.Started;

        Assert.Equal(HttpStatusCode.OK, (await SendAsync(client, upload, file, 0)).StatusCode);
        await CompleteAsync(client, upload);
        held.Release();

        var response = await late;
        var stored = await File.ReadAllBytesAsync(
            host.Services.GetRequiredService<AudioStorage>().OriginalPath(upload), Token);
        Assert.Equal(Hash(file), Hash(stored));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>Corps lent : le serveur commence à le lire, la fin n'arrive qu'à la demande.</summary>
    private sealed class HeldContent(byte[] data) : HttpContent
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Started => _started.Task;

        public void Release() => _released.TrySetResult();

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            // Plus que la mémoire tampon du serveur de test : l'écriture attend qu'il lise.
            var first = data.Length - 1;
            await stream.WriteAsync(data.AsMemory(0, first));
            await stream.FlushAsync();
            _started.TrySetResult();
            await _released.Task;
            await stream.WriteAsync(data.AsMemory(first));
        }

        protected override bool TryComputeLength(out long length)
        {
            length = data.Length;
            return true;
        }
    }

    private sealed class Disk
    {
        public long Free { get; set; }
    }

    private sealed class SharedDisk(IOptions<AudioOptions> options, Disk disk) : AudioStorage(options)
    {
        public override DiskSpace Space() => new(long.MaxValue, disk.Free);
    }

    private static async Task RunMaintenanceAsync(PortalHost host)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetRequiredKeyedService<IJobHandler>(AudioMaintenance.Type);
        await handler.HandleAsync(null!, Token);
    }

    private static async Task<(PortalClient Client, Guid Show)> ContributorAsync(PortalHost host)
    {
        var show = await host.AddShowAsync("Météo");
        await host.AddUserAsync("chronique@example.test", otp: false, new Grant(Role.Contributor, show));
        return (await host.SignInAsync("chronique@example.test"), show);
    }

    private static string Hash(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    private static async Task<JsonElement> StartAsync(
        PortalClient client, Guid show, string name, byte[] file, bool recording = false)
    {
        var response = await client.PostAsync("/api/uploads", new
        {
            showId = show,
            recording,
            fileName = name,
            size = file.Length,
            fingerprint = Hash(file[..Math.Min(Chunk, file.Length)]),
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Token);
    }

    private static Task<HttpResponseMessage> SendAsync(PortalClient client, Guid uploadId, byte[] file, int offset)
    {
        var chunk = file[offset..Math.Min(offset + Chunk, file.Length)];
        return client.PutBytesAsync($"/api/uploads/{uploadId}?offset={offset}", chunk, Hash(chunk));
    }

    private static async Task<Guid> CompleteAsync(PortalClient client, Guid uploadId)
    {
        var response = await client.PostAsync($"/api/uploads/{uploadId}/complete");
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("id").GetGuid();
    }

    internal static async Task<Guid> DepositAsync(
        PortalClient client, Guid show, string name, byte[] file, bool recording = false)
    {
        var uploadId = (await StartAsync(client, show, name, file, recording)).GetProperty("id").GetGuid();
        for (var offset = 0; offset < file.Length; offset += Chunk)
        {
            Assert.Equal(HttpStatusCode.OK, (await SendAsync(client, uploadId, file, offset)).StatusCode);
        }

        return await CompleteAsync(client, uploadId);
    }

    private static async Task<JsonElement> SoundAsync(PortalClient client, Guid id) =>
        (await client.JsonAsync("/api/sounds")).EnumerateArray().Single(s => s.GetProperty("id").GetGuid() == id);

    /// <summary>Un vrai son, fabriqué par FFmpeg.</summary>
    private static async Task<byte[]> ToneAsync(string extension, int seconds)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.{extension}");
        using var process = Process.Start("ffmpeg",
        [
            "-v", "error", "-f", "lavfi", "-i", $"sine=frequency=440:duration={seconds}", "-ac", "2", "-ar", "44100",
            "-strict", "-2", path,
        ]);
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

    /// <summary>Une prise comme en font les navigateurs : fragmentée en MP4, pour survivre à une coupure.</summary>
    private static async Task<byte[]> TakeAsync(string extension, string codec, int seconds, bool video = false)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.{extension}");
        List<string> arguments = ["-v", "error"];
        if (video)
        {
            arguments.AddRange(["-f", "lavfi", "-i", $"testsrc=duration={seconds}:size=64x64:rate=5"]);
        }

        arguments.AddRange(["-f", "lavfi", "-i", $"sine=frequency=440:duration={seconds}", "-ac", "1", "-ar", "48000",
            "-c:a", codec]);
        if (extension == "mp4")
        {
            arguments.AddRange(["-movflags", "frag_keyframe+empty_moov", "-frag_duration", "500000"]);
        }

        arguments.Add(path);
        using var process = Process.Start("ffmpeg", arguments);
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
