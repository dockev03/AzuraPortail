using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Infrastructure.Notifications;
using AzuraPortail.Infrastructure.Recordings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Api.Tests;

/// <summary>
/// Émissions enregistrées (PAD-01, PAD-02). On est mercredi 10 juin 2026 à 14 h à Paris ; l'émission enregistrée
/// passe chaque mercredi de 7 h à 8 h, la prochaine fois le 17 à 05:00 UTC.
/// </summary>
public sealed class RecordingTests
{
    private const string Date = "2026-06-17";
    private const string Root = "/api/recorded-shows";

    private static readonly DateTimeOffset _start = new(2026, 6, 17, 5, 0, 0, TimeSpan.Zero);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Parts_tracks_and_ad_breaks_make_a_ready_show()
    {
        await using var world = await World.StartAsync();
        var host = await world.UserAsync("anim@example.test", new Grant(Role.Host, world.Show));
        await world.AddScreenAsync(_start.AddMinutes(20));

        var listed = (await host.JsonAsync(Root)).GetProperty("items").EnumerateArray()
            .Single(i => i.GetProperty("date").GetString() == Date);
        Assert.Equal(JsonValueKind.Null, listed.GetProperty("recordingId").ValueKind);
        var id = await world.CreateAsync(host);
        Assert.Equal(HttpStatusCode.Conflict,
            (await host.PostAsync(Root, new { date = Date, blockKey = world.Key })).StatusCode);
        var first = await AddPartAsync(host, id);
        var second = await AddPartAsync(host, id);
        await UploadAsync(host, first, "Partie 1.mp3", await ToneAsync("mp3", 3));
        Assert.Equal("uploading", await StatusAsync(host, id));
        await UploadAsync(host, second, "Partie 2.wav", await ToneAsync("wav", 2));
        Assert.Equal("analyzing", await StatusAsync(host, id));
        await world.Host.RunJobsAsync();

        Assert.Equal(HttpStatusCode.NoContent,
            (await host.PutAsync($"{Root}/{id}/parts/{first}", new { adBreakAfter = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await host.PutAsync(
            $"{Root}/{id}/parts/{first}/tracks",
            new { tracks = new[] { new { offsetMs = 1000, title = "Été indien", artist = "Joe Dassin" } } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.PutAsync(
            $"{Root}/{id}/parts/{first}/tracks",
            new { tracks = new[] { new { offsetMs = 600_000, title = "Trop loin" } } })).StatusCode);

        var detail = await host.JsonAsync($"{Root}/{id}");
        Assert.Equal("ready", detail.GetProperty("status").GetString());
        Assert.Equal("Matinale", detail.GetProperty("title").GetString());
        Assert.Equal(["too_short_for_slot"], detail.GetProperty("problems").EnumerateArray().Select(p => p.GetString()));
        Assert.Equal("2026-06-17T06:00:00+02:00", detail.GetProperty("frozenAt").GetString());
        // Dû à 7 h 20, l'écran n'a que l'émission de 5 s devant lui : il passe à son heure, après elle.
        var screen = detail.GetProperty("screens")[0];
        Assert.Equal(30_000, screen.GetProperty("durationMs").GetInt32());
        Assert.Equal((false, JsonValueKind.Null),
            (screen.GetProperty("unplaced").GetBoolean(), screen.GetProperty("expectedAt").ValueKind));
        Assert.False(screen.TryGetProperty("label", out _));
        Assert.Equal("waiting", detail.GetProperty("state").GetString());
        var parts = detail.GetProperty("parts");
        Assert.Equal("2026-06-17T07:00:00+02:00", parts[0].GetProperty("expectedAt").GetString());
        Assert.Equal((false, JsonValueKind.Null),
            (parts[0].GetProperty("wontAir").GetBoolean(), parts[0].GetProperty("airStatus").ValueKind));
        Assert.True(parts[0].GetProperty("adBreakAfter").GetBoolean());
        Assert.Equal(1000, parts[0].GetProperty("tracks")[0].GetProperty("offsetMs").GetInt32());
        var preview = await host.GetAsync($"{Root}/{id}/parts/{first}/preview");
        Assert.Equal("audio/mpeg", preview.Content.Headers.ContentType?.MediaType);

        Assert.Equal(HttpStatusCode.NoContent, (await host.PutAsync(
            $"{Root}/{id}/parts/order", new { partIds = new[] { second, first } })).StatusCode);
        Assert.Equal(second, (await host.JsonAsync($"{Root}/{id}")).GetProperty("parts")[0].GetProperty("id").GetGuid());

        // Une partie n'est pas un son de l'émission : aucun autre chemin ne la mène à l'antenne.
        Assert.Empty((await host.JsonAsync("/api/sounds")).EnumerateArray());
        await world.Host.WithDbAsync(async db => Assert.All(
            await db.AudioAssets.ToListAsync(Token),
            a => Assert.True(a is { Kind: AudioKind.Recorded, ShowId: null })));
        await world.Host.WithDbAsync(async db =>
        {
            var sound = await db.AudioAssets.FirstAsync(Token);
            Assert.Equal(HttpStatusCode.NotFound, (await host.GetAsync($"/api/sounds/{sound.Id}/preview")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await host.DeleteAsync($"/api/sounds/{sound.Id}")).StatusCode);
        });
    }

    [Fact]
    public async Task Rights_follow_the_show_of_the_slot()
    {
        await using var world = await World.StartAsync();
        var other = await world.Host.AddShowAsync("Nocturne");
        var contributor = await world.UserAsync("chro@example.test", new Grant(Role.Contributor, world.Show));
        var stranger = await world.UserAsync("autre@example.test", new Grant(Role.Host, other));
        var editor = await world.UserAsync("monteur@example.test", new Grant(Role.Editor, null));
        var id = await world.CreateAsync(contributor);
        var part = await AddPartAsync(contributor, id);

        foreach (var client in new[] { stranger, editor })
        {
            Assert.Empty((await client.JsonAsync(Root)).GetProperty("items").EnumerateArray());
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Root}/{id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,
                (await client.PostAsync(Root, new { date = Date, blockKey = world.Key })).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"{Root}/{id}/parts")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"{Root}/{id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/uploads", new
            {
                recordingPartId = part,
                fileName = "a.mp3",
                size = 10,
                fingerprint = new string('a', 64),
            })).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await world.Host.Client().GetAsync(Root)).StatusCode);
    }

    [Fact]
    public async Task A_cut_upload_resumes_and_a_fake_audio_file_is_refused()
    {
        await using var world = await World.StartAsync();
        var host = await world.UserAsync("anim@example.test", new Grant(Role.Host, world.Show));
        var id = await world.CreateAsync(host);
        var part = await AddPartAsync(host, id);
        var file = await ToneAsync("wav", 40);
        Assert.True(file.Length > AudioRules.ChunkBytes);

        var started = await StartUploadAsync(host, part, "Longue.wav", file);
        var upload = started.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(host, upload, file, 0)).StatusCode);
        var cut = (await host.JsonAsync($"{Root}/{id}")).GetProperty("parts")[0];
        Assert.Equal(AudioRules.ChunkBytes, cut.GetProperty("receivedBytes").GetInt64());

        // Le même fichier, redonné plus tard : l'envoi reprend où il s'est arrêté.
        var resumed = await StartUploadAsync(host, part, "Longue.wav", file);
        Assert.Equal(upload, resumed.GetProperty("id").GetGuid());
        Assert.Equal(AudioRules.ChunkBytes, resumed.GetProperty("received").GetInt64());
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(host, upload, file, AudioRules.ChunkBytes)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await host.PostAsync($"/api/uploads/{upload}/complete")).StatusCode);
        await world.Host.RunJobsAsync();
        Assert.Equal("ready", await StatusAsync(host, id));

        // Remplacer le fichier : l'ancien part à la corbeille.
        await UploadAsync(host, part, "faux.mp3", "pas du son"u8.ToArray());
        await world.Host.RunJobsAsync();
        var detail = await host.JsonAsync($"{Root}/{id}");
        Assert.Equal("rejected", detail.GetProperty("status").GetString());
        Assert.Equal("not_audio", detail.GetProperty("parts")[0].GetProperty("rejection").GetString());
        await world.Host.WithDbAsync(async db => Assert.Equal(
            1, await db.AudioAssets.IgnoreQueryFilters().CountAsync(a => a.DeletedAt != null, Token)));

        Assert.Equal(HttpStatusCode.NoContent, (await host.DeleteAsync($"{Root}/{id}/parts/{part}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await host.DeleteAsync($"{Root}/{id}")).StatusCode);
        await world.Host.WithDbAsync(async db => Assert.Empty(await db.AudioAssets.ToListAsync(Token)));
    }

    [Fact]
    public async Task Nothing_changes_once_the_show_is_frozen()
    {
        await using var world = await World.StartAsync();
        var host = await world.UserAsync("anim@example.test", new Grant(Role.Host, world.Show));
        var id = await world.CreateAsync(host);
        var part = await AddPartAsync(host, id);
        var file = await ToneAsync("mp3", 2);
        var upload = (await StartUploadAsync(host, part, "a.mp3", file)).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(host, upload, file, 0)).StatusCode);

        world.Host.Time.Now = _start.AddHours(-1);
        host = await world.Host.SignInAsync("anim@example.test");

        var refused = new[]
        {
            await host.PostAsync($"/api/uploads/{upload}/complete"),
            await host.PostAsync($"{Root}/{id}/parts"),
            await host.PutAsync($"{Root}/{id}", new { title = "Non" }),
            await host.PutAsync($"{Root}/{id}/parts/{part}", new { adBreakAfter = true }),
            await host.PutAsync($"{Root}/{id}/parts/{part}/tracks", new { tracks = Array.Empty<object>() }),
            await host.DeleteAsync($"{Root}/{id}/parts/{part}"),
            await host.DeleteAsync($"{Root}/{id}"),
        };
        foreach (var response in refused)
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("recording_frozen", await PortalClient.CodeAsync(response));
        }

        Assert.True((await host.JsonAsync($"{Root}/{id}")).GetProperty("frozen").GetBoolean());
    }

    [Fact]
    public async Task A_slot_that_leaves_the_schedule_is_signalled_and_only_deletion_remains()
    {
        await using var world = await World.StartAsync();
        var host = await world.UserAsync("anim@example.test", new Grant(Role.Host, world.Show));
        var id = await world.CreateAsync(host);

        await world.PublishAsync();

        var item = (await host.JsonAsync(Root)).GetProperty("items").EnumerateArray().Single();
        Assert.True(item.GetProperty("slotGone").GetBoolean());
        Assert.Equal(["slot_gone"], (await host.JsonAsync($"{Root}/{id}")).GetProperty("problems")
            .EnumerateArray().Select(p => p.GetString()));
        var refused = await host.PostAsync($"{Root}/{id}/parts");
        Assert.Equal("recording_slot_gone", await PortalClient.CodeAsync(refused));
        Assert.Equal(HttpStatusCode.NoContent, (await host.DeleteAsync($"{Root}/{id}")).StatusCode);
    }

    [Fact]
    public async Task Authors_then_managers_are_warned_once_when_no_show_is_ready()
    {
        await using var world = await World.StartAsync();
        var author = await world.Host.AddUserAsync("anim@example.test", otp: false, new Grant(Role.Host, world.Show));

        await world.WatchAsync(_start.AddHours(-24).AddMinutes(-1));
        Assert.Empty(await world.WarnedAsync());

        await world.WatchAsync(_start.AddHours(-24));
        await world.WatchAsync(_start.AddHours(-23));
        Assert.Equal([author], await world.WarnedAsync());

        await world.WatchAsync(_start.AddHours(-3));
        await world.WatchAsync(_start.AddHours(-2));
        Assert.Equal(2, (await world.WarnedAsync()).Count);
    }

    [Fact]
    public async Task A_ready_show_raises_no_warning()
    {
        await using var world = await World.StartAsync();
        var host = await world.UserAsync("anim@example.test", new Grant(Role.Host, world.Show));
        var id = await world.CreateAsync(host);
        await UploadAsync(host, await AddPartAsync(host, id), "a.mp3", await ToneAsync("mp3", 2));
        await world.Host.RunJobsAsync();

        await world.WatchAsync(_start.AddHours(-2));

        Assert.Empty(await world.WarnedAsync());
    }

    private static async Task<string?> StatusAsync(PortalClient client, Guid id) =>
        (await client.JsonAsync($"{Root}/{id}")).GetProperty("status").GetString();

    private static async Task<Guid> AddPartAsync(PortalClient client, Guid id)
    {
        var response = await client.PostAsync($"{Root}/{id}/parts");
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await IdAsync(response);
    }

    private static async Task<Guid> IdAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("id").GetGuid();

    private static async Task<JsonElement> StartUploadAsync(PortalClient client, Guid part, string name, byte[] file)
    {
        var response = await client.PostAsync("/api/uploads", new
        {
            recordingPartId = part,
            fileName = name,
            size = file.Length,
            fingerprint = Hash(file[..Math.Min(AudioRules.ChunkBytes, file.Length)]),
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Token);
    }

    private static Task<HttpResponseMessage> SendAsync(PortalClient client, Guid upload, byte[] file, int offset)
    {
        var chunk = file[offset..Math.Min(offset + AudioRules.ChunkBytes, file.Length)];
        return client.PutBytesAsync($"/api/uploads/{upload}?offset={offset}", chunk, Hash(chunk));
    }

    private static async Task UploadAsync(PortalClient client, Guid part, string name, byte[] file)
    {
        var upload = (await StartUploadAsync(client, part, name, file)).GetProperty("id").GetGuid();
        for (var offset = 0; offset < file.Length; offset += AudioRules.ChunkBytes)
        {
            Assert.Equal(HttpStatusCode.OK, (await SendAsync(client, upload, file, offset)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Created, (await client.PostAsync($"/api/uploads/{upload}/complete")).StatusCode);
    }

    internal static string Hash(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    internal static async Task<byte[]> ToneAsync(string extension, int seconds)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.{extension}");
        using var process = Process.Start("ffmpeg",
        [
            "-v", "error", "-f", "lavfi", "-i", $"sine=frequency=440:duration={seconds}", "-ac", "2", "-ar", "44100",
            path,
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

    internal sealed class World : IAsyncDisposable
    {
        private Guid _author;

        private World(PortalHost host, Guid show)
        {
            Host = host;
            Show = show;
        }

        public PortalHost Host { get; }

        public Guid Show { get; }

        public Guid Key { get; } = Guid.NewGuid();

        public static async Task<World> StartAsync()
        {
            var host = await PortalHost.StartAsync();
            var world = new World(host, await host.AddShowAsync("Matinale"));
            world._author = await host.AddUserAsync(
                "resp@example.test", otp: true, new Grant(Role.StationManager, null));
            await world.PublishAsync(new TemplateSlot
            {
                StationId = Guid.Empty,
                Key = world.Key,
                Day = DayOfWeek.Wednesday,
                Time = new(7, 0),
                DurationMinutes = 60,
                Kind = ScheduleKind.Recorded,
                ShowId = world.Show,
            });
            return world;
        }

        public Task PublishAsync(params TemplateSlot[] slots) => Host.WithDbAsync(async db =>
        {
            var station = await db.Stations.Select(s => s.Id).SingleAsync(Token);
            var version = new ScheduleVersion
            {
                StationId = station,
                AuthorId = _author,
                Status = ScheduleStatus.Published,
                Number = await db.ScheduleVersions.CountAsync(Token) + 1,
                PublishedAt = Host.Time.Now,
            };
            version.Slots.AddRange(slots.Select(s => new TemplateSlot
            {
                StationId = station,
                Key = s.Key,
                Day = s.Day,
                Time = s.Time,
                DurationMinutes = s.DurationMinutes,
                Kind = s.Kind,
                ShowId = s.ShowId,
            }));
            db.ScheduleVersions.Add(version);
            await db.SaveChangesAsync(Token);
        });

        public async Task<PortalClient> UserAsync(string email, Grant grant)
        {
            await Host.AddUserAsync(email, otp: false, grant);
            return await Host.SignInAsync(email);
        }

        public async Task<Guid> CreateAsync(PortalClient client)
        {
            var response = await client.PostAsync(Root, new { date = Date, blockKey = Key });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return await IdAsync(response);
        }

        public async Task WatchAsync(DateTimeOffset now)
        {
            Host.Time.Now = now;
            await using var scope = Host.Services.CreateAsyncScope();
            var watcher = ActivatorUtilities.CreateInstance<RecordingWatcher>(scope.ServiceProvider);
            await watcher.HandleAsync(null!, Token);
        }

        public async Task<List<Guid>> WarnedAsync()
        {
            List<Guid> users = [];
            await Host.WithDbAsync(async db => users = await db.Notifications
                .Where(n => n.Type == NotificationType.RecordingMissing).OrderBy(n => n.CreatedAt)
                .Select(n => n.UserId).ToListAsync(Token));
            return users;
        }

        public Task AddScreenAsync(DateTimeOffset dueAt) => Host.WithDbAsync(async db =>
        {
            var item = new PlayoutItem
            {
                StationId = await db.Stations.Select(s => s.Id).SingleAsync(Token),
                Source = PlayoutSource.AdBreak,
                Label = "Écran",
                DueAt = dueAt,
                WindowEnd = dueAt.AddMinutes(5),
                Mode = PlayoutMode.Soft,
                Priority = 1,
            };
            item.Media.Add(new PlayoutItemMedia
            {
                ItemId = item.Id,
                Position = 0,
                MediaRef = "spot",
                Title = "Spot",
                DurationMs = 30_000,
            });
            db.PlayoutItems.Add(item);
            await db.SaveChangesAsync(Token);
        });

        public ValueTask DisposeAsync() => Host.DisposeAsync();
    }
}
