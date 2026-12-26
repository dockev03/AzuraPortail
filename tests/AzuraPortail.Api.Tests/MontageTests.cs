using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Notifications;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Montage;
using AzuraPortail.Infrastructure.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Api.Tests;

/// <summary>CHR-09, sur de vrais sons.</summary>
public sealed class MontageTests
{
    /// <summary>Déjà au volume visé : pas de version corrigée pour brouiller les comptes.</summary>
    private const string Tone = "aevalsrc='0.24*sin(2*PI*440*t)':d=6:s=44100";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_take_is_mounted_returned_mounted_again_and_accepted()
    {
        await using var studio = await Studio.StartAsync();
        var (host, author, editor, id) = (studio.Host, studio.Author, studio.Editor, studio.Sound);
        var task = await studio.RequestAsync(studio.EditorId);

        var seen = await TaskAsync(editor);
        Assert.Equal(("editor", "assigned", true), (Text(seen, "seat"), Text(seen, "status"), Flag(seen, "canWork")));
        var source = seen.GetProperty("source").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(editor, $"/api/montage/{task}/preview?version={source}"));
        var download = await editor.GetAsync($"/api/montage/{task}/source");
        Assert.Equal(studio.File, await download.Content.ReadAsByteArrayAsync(Token));
        Assert.EndsWith(".wav", download.Content.Headers.ContentDisposition!.FileName!.Trim('"'), StringComparison.Ordinal);

        await studio.RenderFileAsync(task, await SoundAsync("aevalsrc='0.05*sin(2*PI*300*t)':d=3:s=44100"));

        var drafted = await TaskAsync(editor);
        var draft = drafted.GetProperty("draft");
        Assert.InRange(draft.GetProperty("durationMs").GetInt32(), 2999, 3001);
        Assert.InRange(draft.GetProperty("lufs").GetDouble(), -17, -15);
        var first = draft.GetProperty("id").GetGuid();

        // Un brouillon n'existe que pour son monteur, et le son ne change pas.
        var owned = await TaskAsync(author);
        Assert.Equal(JsonValueKind.Null, owned.GetProperty("draft").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(author, $"/api/montage/{task}/preview?version={first}"));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(author, $"/api/sounds/{id}/preview?version={first}"));
        var sound = await SoundViewAsync(author);
        Assert.Single(sound.GetProperty("versions").EnumerateArray());

        Assert.Equal(HttpStatusCode.NoContent,
            (await editor.PostAsync($"/api/montage/{task}/deliver", new { versionId = first })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(author, $"/api/montage/{task}/preview?version={first}"));
        Assert.Equal(HttpStatusCode.NotFound,
            (await author.PutAsync($"/api/sounds/{id}/version", new { versionId = first })).StatusCode);
        var comment = await author.PostAsync($"/api/montage/{task}/comments",
            new { versionId = first, positionMs = 1500, text = " Couper le souffle " });
        Assert.Equal(HttpStatusCode.Created, comment.StatusCode);
        Assert.Equal("invalid_request", await PortalClient.CodeAsync(await author.PostAsync(
            $"/api/montage/{task}/comments", new { versionId = first, positionMs = 60_000, text = "Trop loin" })));
        Assert.Equal("invalid_request", await PortalClient.CodeAsync(await author.PostAsync(
            $"/api/montage/{task}/return", new { versionId = first, reason = " " })));
        Assert.Equal(HttpStatusCode.NoContent, (await author.PostAsync(
            $"/api/montage/{task}/return", new { versionId = first, reason = "Fin trop sèche" })).StatusCode);

        var returned = await TaskAsync(editor);
        Assert.Equal(("returned", "Fin trop sèche", true),
            (Text(returned, "status"), Text(returned, "returnReason"), Flag(returned, "canWork")));
        var said = Assert.Single(returned.GetProperty("comments").EnumerateArray());
        Assert.Equal(("Couper le souffle", 1500, false),
            (Text(said, "text"), said.GetProperty("positionMs").GetInt32(), Flag(said, "mine")));

        // Cette fois par la découpe du portail, à partir du brut.
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(editor, $"/api/montage/{task}/peaks"));
        Assert.Equal(HttpStatusCode.Accepted,
            (await editor.PostAsync($"/api/montage/{task}/edit", Edit(1000, 5000))).StatusCode);
        Assert.Equal("montage_rendering", await PortalClient.CodeAsync(
            await editor.PostAsync($"/api/montage/{task}/edit", Edit(1000, 4000))));
        await host.RunJobsAsync();
        var second = (await TaskAsync(editor)).GetProperty("draft").GetProperty("id").GetGuid();
        await editor.PostAsync($"/api/montage/{task}/deliver", new { versionId = second });
        Assert.Equal("montage_changed", await PortalClient.CodeAsync(
            await author.PostAsync($"/api/montage/{task}/accept", new { versionId = first })));
        Assert.Equal(HttpStatusCode.Forbidden,
            (await editor.PostAsync($"/api/montage/{task}/accept", new { versionId = second })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent,
            (await author.PostAsync($"/api/montage/{task}/accept", new { versionId = second })).StatusCode);

        sound = await SoundViewAsync(author);
        Assert.Equal(second, sound.GetProperty("versionId").GetGuid());
        Assert.Equal(["upload", "montage"],
            sound.GetProperty("versions").EnumerateArray().Select(v => Text(v, "origin")).Order().Reverse());

        // Fin d'accès : une ligne d'historique, rien d'autre.
        var past = await TaskAsync(editor);
        Assert.Equal(("past", "accepted"), (Text(past, "seat"), Text(past, "status")));
        Assert.Equal(JsonValueKind.Null, past.GetProperty("instructions").ValueKind);
        Assert.Equal(JsonValueKind.Null, past.GetProperty("source").ValueKind);
        Assert.Empty(past.GetProperty("comments").EnumerateArray());
        Assert.Empty(past.GetProperty("delivered").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(editor, $"/api/montage/{task}/preview?version={source}"));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(editor, $"/api/montage/{task}/source"));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(editor, $"/api/montage/{task}/peaks"));

        await host.WithDbAsync(async db =>
        {
            var storage = host.Services.GetRequiredService<AudioStorage>();
            var versions = await db.AudioVersions.OrderBy(v => v.Number).ToListAsync(Token);
            Assert.All(versions, v => Assert.True(File.Exists(storage.SourcePath(v)), $"{v.Number} {v.Origin}"));
            Assert.Equal(studio.File, await File.ReadAllBytesAsync(storage.SourcePath(versions[0]), Token));
            Assert.Equal(storage.OriginalPath(versions[1].FileId), storage.SourcePath(versions[1]));
            Assert.Equal(AudioOrigin.Montage, versions[1].Origin);
            Assert.Equal(2, versions.Count(v => v.DeliveredAt != null));
            var actions = await db.AuditEntries.Select(a => a.Action).ToListAsync(Token);
            Assert.Contains(AuditActions.MontageSourceDownloaded, actions);
            Assert.Contains(AuditActions.MontageReturned, actions);
            var sent = await db.Notifications.Select(n => n.Type).ToListAsync(Token);
            Assert.Contains(NotificationType.MontageAssigned, sent);
            Assert.Contains(NotificationType.MontageReturned, sent);
            Assert.Contains(NotificationType.MontageAccepted, sent);
            Assert.Equal(2, sent.Count(t => t == NotificationType.MontageDelivered));
        });
    }

    [Fact]
    public async Task An_editor_sees_only_their_own_and_open_tasks()
    {
        await using var studio = await Studio.StartAsync();
        var other = await studio.AddEditorAsync("autre@example.test", studio.Show);
        var elsewhere = await studio.AddEditorAsync("ailleurs@example.test", await studio.Host.AddShowAsync("Info"));
        var task = await studio.RequestAsync(studio.EditorId);
        var source = (await TaskAsync(studio.Editor)).GetProperty("source").GetProperty("id").GetGuid();

        foreach (var stranger in new[] { other.Client, elsewhere.Client })
        {
            Assert.Empty((await stranger.JsonAsync("/api/montage")).EnumerateArray());
            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(stranger, $"/api/montage/{task}/preview?version={source}"));
            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(stranger, $"/api/montage/{task}/source"));
            foreach (var path in new[] { "take", "release", "cancel" })
            {
                Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsync($"/api/montage/{task}/{path}")).StatusCode);
            }

            Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsync($"/api/montage/{task}/comments",
                new { versionId = source, text = "Bonjour" })).StatusCode);
        }

        // Les routes des sons restent fermées au monteur.
        Assert.Empty((await studio.Editor.JsonAsync("/api/sounds")).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(studio.Editor, $"/api/sounds/{studio.Sound}/preview"));
        Assert.Equal(HttpStatusCode.Forbidden,
            await StatusAsync(studio.Editor, $"/api/montage/editors?showId={studio.Show}"));
        Assert.Equal("montage_active", await PortalClient.CodeAsync(await studio.PostRequestAsync(null)));

        // Réattribuée : l'ancien monteur ne voit plus rien.
        Assert.Equal(HttpStatusCode.NoContent, (await studio.Author.PutAsync($"/api/montage/{task}",
            new { editorId = other.Id, instructions = "Autre", date = "2026-06-21", time = "10:00:00" })).StatusCode);
        Assert.Empty((await studio.Editor.JsonAsync("/api/montage")).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(studio.Editor, $"/api/montage/{task}/source"));
        Assert.Equal("assigned", Text(await TaskAsync(other.Client), "status"));

        // Le son part à la corbeille : la tâche disparaît.
        Assert.Equal(HttpStatusCode.NoContent, (await studio.Author.DeleteAsync($"/api/sounds/{studio.Sound}")).StatusCode);
        Assert.Empty((await other.Client.JsonAsync("/api/montage")).EnumerateArray());
    }

    [Fact]
    public async Task An_open_task_goes_to_the_first_editor_who_takes_it()
    {
        await using var studio = await Studio.StartAsync();
        var other = await studio.AddEditorAsync("autre@example.test", studio.Show);
        var task = await studio.RequestAsync(editorId: null);

        var offered = await TaskAsync(other.Client);
        Assert.Equal(("offered", true, false), (Text(offered, "seat"), Flag(offered, "canTake"), Flag(offered, "canWork")));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(other.Client, $"/api/montage/{task}/source"));
        var source = offered.GetProperty("source").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(other.Client, $"/api/montage/{task}/preview?version={source}"));

        var race = await Task.WhenAll(
            studio.Editor.PostAsync($"/api/montage/{task}/take"), other.Client.PostAsync($"/api/montage/{task}/take"));

        var winner = race[0].StatusCode == HttpStatusCode.NoContent ? studio.Editor : other.Client;
        var loser = winner == studio.Editor ? other.Client : studio.Editor;
        Assert.Equal("montage_taken", await PortalClient.CodeAsync(race.Single(r => !r.IsSuccessStatusCode)));
        Assert.Empty((await loser.JsonAsync("/api/montage")).EnumerateArray());
        Assert.True(Flag(await TaskAsync(winner), "canRelease"));

        Assert.Equal(HttpStatusCode.NoContent, (await winner.PostAsync($"/api/montage/{task}/release")).StatusCode);
        Assert.Equal("offered", Text(await TaskAsync(loser), "seat"));
    }

    [Fact]
    public async Task A_refused_file_leaves_no_version_and_a_sound_cut_keeps_the_drafts()
    {
        await using var studio = await Studio.StartAsync();
        var task = await studio.RequestAsync(studio.EditorId);
        Assert.False(Flag(await TaskAsync(studio.Editor), "canRelease"));

        await studio.RenderFileAsync(task, "ceci n'est pas un son"u8.ToArray());

        var refused = await TaskAsync(studio.Editor);
        Assert.Equal(("failed", "not_audio"), (Text(refused, "renderStatus"), Text(refused, "renderError")));
        await studio.Host.WithDbAsync(async db => Assert.Equal(1, await db.AudioVersions.CountAsync(Token)));

        await studio.RenderFileAsync(task, await SoundAsync(Tone));
        var draft = (await TaskAsync(studio.Editor)).GetProperty("draft").GetProperty("id").GetGuid();

        // La découpe du propriétaire ne remplace que les siennes.
        Assert.Equal(HttpStatusCode.Accepted,
            (await studio.Author.PostAsync($"/api/sounds/{studio.Sound}/edit", Edit(100, 5000))).StatusCode);
        await studio.Host.RunJobsAsync();

        Assert.Equal(draft, (await TaskAsync(studio.Editor)).GetProperty("draft").GetProperty("id").GetGuid());

        // Une découpe du monteur remplace son brouillon, pas la découpe du propriétaire.
        await studio.Editor.PostAsync($"/api/montage/{task}/edit", Edit(200, 4000));
        await studio.Host.RunJobsAsync();
        await studio.Host.WithDbAsync(async db =>
        {
            var storage = studio.Host.Services.GetRequiredService<AudioStorage>();
            var versions = await db.AudioVersions.OrderBy(v => v.Number).ToListAsync(Token);
            Assert.Equal([AudioOrigin.Upload, AudioOrigin.Edit, AudioOrigin.Edit], versions.Select(v => v.Origin));
            Assert.Single(versions, v => v.MontageTaskId == task);
            Assert.Single(Directory.GetFiles(Path.GetDirectoryName(storage.OriginalPath(Guid.Empty))!));
            Assert.Equal(2, Directory.GetFiles(Path.GetDirectoryName(storage.CorrectedPath(Guid.Empty))!).Length);
        });
    }

    [Fact]
    public async Task Accepting_cancels_the_approval_and_the_editor_cannot_approve_their_own_cut()
    {
        await using var studio = await Studio.StartAsync();
        var managerId = await studio.Host.AddUserAsync("resp@example.test", otp: true,
            new Grant(Role.StationManager, null), new Grant(Role.Editor, null));
        var secondId = await studio.Host.AddUserAsync("chef@example.test", otp: true, new Grant(Role.StationManager, null));
        Assert.NotEqual(managerId, secondId);
        var manager = await studio.Host.SignInAsync("resp@example.test");
        var chief = await studio.Host.SignInAsync("chef@example.test");
        await studio.Author.PostAsync("/api/segments",
            new { showId = studio.Show, soundId = studio.Sound, date = "2026-06-30", time = "07:30:00" });
        async Task<JsonElement> SegmentAsync() =>
            Assert.Single((await chief.JsonAsync("/api/segments")).EnumerateArray());
        var segment = await SegmentAsync();
        var path = $"/api/segments/{segment.GetProperty("id").GetGuid()}/approve";
        Assert.Equal(HttpStatusCode.NoContent,
            (await chief.PostAsync(path, new { versionId = segment.GetProperty("versionId").GetGuid() })).StatusCode);

        var task = await studio.RequestAsync(managerId);
        await manager.PostAsync($"/api/montage/{task}/edit", Edit(500, 5000));
        await studio.Host.RunJobsAsync();
        var draft = (await TaskAsync(manager)).GetProperty("draft").GetProperty("id").GetGuid();
        await manager.PostAsync($"/api/montage/{task}/deliver", new { versionId = draft });
        Assert.Equal("approved", Text(await SegmentAsync(), "status"));

        Assert.Equal(HttpStatusCode.NoContent,
            (await studio.Author.PostAsync($"/api/montage/{task}/accept", new { versionId = draft })).StatusCode);

        Assert.Equal("submitted", Text(await SegmentAsync(), "status"));
        Assert.Equal("segment_self_approval",
            await PortalClient.CodeAsync(await manager.PostAsync(path, new { versionId = draft })));
        Assert.Equal(HttpStatusCode.NoContent, (await chief.PostAsync(path, new { versionId = draft })).StatusCode);
    }

    [Fact]
    public async Task A_missed_deadline_is_reported_once_in_station_time()
    {
        await using var studio = await Studio.StartAsync();
        Assert.Equal("montage_due", await PortalClient.CodeAsync(
            await studio.PostRequestAsync(studio.EditorId, "2026-06-10", "09:00:00")));
        // 08:00 à la station le lendemain du passage à l'heure d'hiver : 07:00 UTC.
        var task = await studio.RequestAsync(studio.EditorId, "2026-10-26", "08:00:00");
        await studio.Host.WithDbAsync(async db => Assert.Equal(
            new DateTimeOffset(2026, 10, 26, 7, 0, 0, TimeSpan.Zero), (await db.MontageTasks.SingleAsync(Token)).DueAt));

        async Task<int> WatchAsync()
        {
            await using var scope = studio.Host.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredKeyedService<IJobHandler>(MontageWatcher.Type)
                .HandleAsync(new Job { Type = MontageWatcher.Type, Payload = "{}" }, Token);
            var count = 0;
            await studio.Host.WithDbAsync(async db => count = await db.Notifications
                .CountAsync(n => n.Type == NotificationType.MontageOverdue, Token));
            return count;
        }

        studio.Host.Time.Now = new(2026, 10, 26, 6, 59, 0, TimeSpan.Zero);
        Assert.Equal(0, await WatchAsync());
        studio.Host.Time.Now = new(2026, 10, 26, 7, 0, 0, TimeSpan.Zero);
        Assert.Equal(2, await WatchAsync());
        Assert.Equal(2, await WatchAsync());
        Assert.NotEqual(Guid.Empty, task);
    }

    private static object Edit(int start, int end) =>
        new { startMs = start, endMs = end, cuts = Array.Empty<object>(), fadeInMs = 0, fadeOutMs = 0 };

    private static string? Text(JsonElement element, string name) => element.GetProperty(name).GetString();

    private static bool Flag(JsonElement element, string name) => element.GetProperty(name).GetBoolean();

    private static async Task<HttpStatusCode> StatusAsync(PortalClient client, string path) =>
        (await client.GetAsync(path)).StatusCode;

    private static async Task<JsonElement> TaskAsync(PortalClient client) =>
        Assert.Single((await client.JsonAsync("/api/montage")).EnumerateArray());

    private static async Task<JsonElement> SoundViewAsync(PortalClient client) =>
        Assert.Single((await client.JsonAsync("/api/sounds")).EnumerateArray());

    private static async Task<byte[]> SoundAsync(string graph)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.wav");
        using var process = Process.Start("ffmpeg", ["-v", "error", "-f", "lavfi", "-i", graph, "-ac", "2", path]);
        await process.WaitForExitAsync(Token);
        Assert.Equal(0, process.ExitCode);
        try
        {
            return await System.IO.File.ReadAllBytesAsync(path, Token);
        }
        finally
        {
            System.IO.File.Delete(path);
        }
    }

    private static async Task<Guid> IdAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Token);
        Assert.True(response.IsSuccessStatusCode, text);
        return JsonDocument.Parse(text).RootElement.GetProperty("id").GetGuid();
    }

    /// <summary>Une chronique, son auteur, un brut déposé et un monteur.</summary>
    private sealed class Studio : IAsyncDisposable
    {
        public required PortalHost Host { get; init; }
        public required Guid Show { get; init; }
        public required PortalClient Author { get; init; }
        public required PortalClient Editor { get; init; }
        public required Guid EditorId { get; init; }
        public required Guid Sound { get; init; }
        public required byte[] File { get; init; }

        public static async Task<Studio> StartAsync()
        {
            var host = await PortalHost.StartAsync();
            var show = await host.AddShowAsync("Météo");
            await host.AddUserAsync("chronique@example.test", otp: false, new Grant(Role.Contributor, show));
            var editorId = await host.AddUserAsync("monteur@example.test", otp: false, new Grant(Role.Editor, null));
            var author = await host.SignInAsync("chronique@example.test");
            var file = await SoundAsync(Tone);
            var sound = await AudioTests.DepositAsync(author, show, "brut.wav", file);
            await host.RunJobsAsync();

            return new()
            {
                Host = host,
                Show = show,
                Author = author,
                Editor = await host.SignInAsync("monteur@example.test"),
                EditorId = editorId,
                Sound = sound,
                File = file,
            };
        }

        public async Task<(PortalClient Client, Guid Id)> AddEditorAsync(string email, Guid show)
        {
            var id = await Host.AddUserAsync(email, otp: false, new Grant(Role.Editor, show));
            return (await Host.SignInAsync(email), id);
        }

        public Task<HttpResponseMessage> PostRequestAsync(
            Guid? editorId, string date = "2026-06-20", string time = "18:00:00") =>
            Author.PostAsync("/api/montage",
                new { soundId = Sound, editorId, instructions = "Retirer les hésitations.", date, time });

        public async Task<Guid> RequestAsync(Guid? editorId, string date = "2026-06-20", string time = "18:00:00") =>
            await IdAsync(await PostRequestAsync(editorId, date, time));

        public async Task RenderFileAsync(Guid task, byte[] file)
        {
            var hash = Convert.ToHexStringLower(SHA256.HashData(file));
            var upload = await IdAsync(await Editor.PostAsync("/api/uploads",
                new { fileName = "rendu.wav", size = file.Length, fingerprint = hash, montageTaskId = task }));
            await Editor.PutBytesAsync($"/api/uploads/{upload}?offset=0", file, hash);
            await IdAsync(await Editor.PostAsync($"/api/uploads/{upload}/complete"));
            await Host.RunJobsAsync();
        }

        public ValueTask DisposeAsync() => Host.DisposeAsync();
    }
}
