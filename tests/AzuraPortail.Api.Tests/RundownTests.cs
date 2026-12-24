using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Schedules;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AzuraPortail.Api.Tests;

/// <summary>Conducteur (GRI-04). On est mercredi 10 juin 2026, l'émission passe chaque mercredi de 7h à 9h à Paris.</summary>
public sealed class RundownTests
{
    private const string Date = "2026-06-10";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rights_follow_the_show_of_the_slot()
    {
        await using var world = await World.StartAsync();
        var other = await world.Host.AddShowAsync("Nocturne");
        var host = await world.UserAsync("anim@example.test", new Grant(Role.Host, world.Show));
        var reader = await world.UserAsync("chro@example.test", new Grant(Role.Contributor, world.Show));
        var stranger = await world.UserAsync("autre@example.test", new Grant(Role.Host, other));
        var editor = await world.UserAsync("monteur@example.test", new Grant(Role.Editor, null));
        var id = await world.AddAsync(host, Mic("Bonjour"));

        Assert.NotEqual(0, (await reader.JsonAsync("/api/rundowns")).GetArrayLength());
        var sheet = await reader.JsonAsync(world.Path);
        Assert.False(sheet.GetProperty("canWrite").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsync(world.Path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await reader.PostAsync(world.Path + "/lines", new { line = Mic("Non") })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsync($"/api/rundowns/lines/{id}/lock")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.DeleteAsync($"/api/rundowns/lines/{id}")).StatusCode);

        foreach (var client in new[] { stranger, editor })
        {
            Assert.Empty((await client.JsonAsync("/api/rundowns")).EnumerateArray());
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(world.Path)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,
                (await client.PostAsync(world.Path + "/lines", new { line = Mic("Non") })).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,
                (await client.PostAsync($"/api/rundowns/lines/{id}/lock")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await world.Host.Client().GetAsync("/api/rundowns")).StatusCode);
    }

    [Fact]
    public async Task Times_follow_the_lines_and_moves_reorder_them()
    {
        await using var world = await World.StartAsync();
        var host = await world.UserAsync("anim@example.test", new Grant(Role.Host, world.Show));
        var first = await world.AddAsync(host, Mic("Ouverture", 600));
        var second = await world.AddAsync(host, new { type = "title", label = "Chanson", artist = "Groupe", durationSeconds = 180 });
        await world.AddAsync(host, new { type = "note", label = "Rappel", fixedTime = "07:30:00", toCut = true });

        var lines = (await world.LinesAsync(host)).ToList();
        Assert.Equal(["2026-06-10T07:00:00+02:00", "2026-06-10T07:10:00+02:00", "2026-06-10T07:30:00+02:00"],
            lines.Select(l => l.GetProperty("start").GetString()));
        Assert.Equal(-1020, lines[2].GetProperty("driftSeconds").GetInt32());

        Assert.Equal(HttpStatusCode.NoContent,
            (await host.PostAsync($"/api/rundowns/lines/{second}/move", new { })).StatusCode);
        Assert.Equal([second, first], (await world.LinesAsync(host)).Take(2).Select(Id));

        Assert.Equal(HttpStatusCode.NoContent, (await host.DeleteAsync($"/api/rundowns/lines/{second}")).StatusCode);
        Assert.Equal(2, (await world.LinesAsync(host)).Count);
        Assert.Equal(HttpStatusCode.NoContent,
            (await host.PostAsync($"/api/rundowns/lines/{second}/restore")).StatusCode);
        Assert.Equal([second, first], (await world.LinesAsync(host)).Take(2).Select(Id));
    }

    [Fact]
    public async Task Line_being_edited_is_closed_to_others_until_the_lock_expires()
    {
        await using var world = await World.StartAsync();
        var one = await world.UserAsync("un@example.test", new Grant(Role.Host, world.Show));
        var two = await world.UserAsync("deux@example.test", new Grant(Role.Host, world.Show));
        var id = await world.AddAsync(one, Mic("Ouverture"));
        var other = await world.AddAsync(one, Mic("Fin"));
        var line = $"/api/rundowns/lines/{id}";

        // Sans verrou, rien ne s'enregistre.
        Assert.Equal("rundown_line_changed", await PortalClient.CodeAsync(
            await one.PutAsync(line, new { version = 1, line = Mic("Sans verrou") })));

        Assert.Equal(HttpStatusCode.NoContent, (await one.PostAsync(line + "/lock")).StatusCode);
        var seen = (await world.LinesAsync(two)).First();
        Assert.Equal("un", seen.GetProperty("lockedBy").GetString());
        foreach (var response in new[]
        {
            await two.PostAsync(line + "/lock"),
            await two.PutAsync(line, new { version = 1, line = Mic("Pris") }),
            await two.PostAsync(line + "/move", new { afterId = other }),
            await two.DeleteAsync(line),
        })
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("rundown_line_locked", await PortalClient.CodeAsync(response));
        }

        // Une autre ligne reste libre, et le verrou d'autrui ne se rend pas.
        Assert.Equal(HttpStatusCode.NoContent, (await two.PostAsync($"/api/rundowns/lines/{other}/lock")).StatusCode);
        await two.DeleteAsync(line + "/lock");
        Assert.Equal(HttpStatusCode.Conflict, (await two.PostAsync(line + "/lock")).StatusCode);

        world.Host.Time.Now += TimeSpan.FromSeconds(61);
        Assert.Equal(HttpStatusCode.NoContent, (await two.PostAsync(line + "/lock")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await two.PutAsync(line, new { version = 1, line = Mic("Repris") })).StatusCode);

        // La première personne revient avec ce qu'elle avait sous les yeux.
        Assert.Equal(HttpStatusCode.NoContent, (await one.PostAsync(line + "/lock")).StatusCode);
        Assert.Equal("rundown_line_changed", await PortalClient.CodeAsync(
            await one.PutAsync(line, new { version = 1, line = Mic("Ancien") })));
        Assert.Equal("Repris", (await world.LinesAsync(one)).First().GetProperty("label").GetString());
    }

    [Fact]
    public async Task Screens_are_inserted_kept_and_moved_only_within_tolerance()
    {
        await using var world = await World.StartAsync();
        var host = await world.UserAsync("anim@example.test", new Grant(Role.Host, world.Show));
        var screen = await world.AddScreenAsync("Écran 7h20", new(2026, 6, 10, 5, 20, 0, TimeSpan.Zero), 10);
        await world.AddScreenAsync("Hors créneau", new(2026, 6, 10, 7, 0, 0, TimeSpan.Zero), 10);

        // Lecture seule : l'écran est là avant même que le conducteur existe.
        var virtualLine = Assert.Single(await world.LinesAsync(host));
        Assert.Equal((screen, "ad_break", "2026-06-10T07:20:00+02:00"),
            (Id(virtualLine), virtualLine.GetProperty("type").GetString(), virtualLine.GetProperty("start").GetString()));

        Assert.Equal(HttpStatusCode.NoContent, (await host.PostAsync(world.Path)).StatusCode);
        var line = Id(Assert.Single(await world.LinesAsync(host)));
        var before = await world.AddAsync(host, Mic("Long", 1500), after: null);
        var after = await world.AddAsync(host, Mic("Fin", 3600));

        foreach (var response in new[]
        {
            await host.DeleteAsync($"/api/rundowns/lines/{line}"),
            await host.PostAsync($"/api/rundowns/lines/{line}/lock"),
        })
        {
            Assert.Equal("rundown_screen_fixed", await PortalClient.CodeAsync(response));
        }

        // Après la première ligne : 7h25, dans la tolérance. Après la seconde : 8h25, refusé.
        Assert.Equal(HttpStatusCode.NoContent,
            (await host.PostAsync($"/api/rundowns/lines/{line}/move", new { afterId = before })).StatusCode);
        Assert.Equal("rundown_screen_tolerance", await PortalClient.CodeAsync(
            await host.PostAsync($"/api/rundowns/lines/{line}/move", new { afterId = after })));
        Assert.Equal([before, line, after], (await world.LinesAsync(host)).Select(Id));

        // Écran annulé dans le plan : il quitte le conducteur.
        await world.Host.WithDbAsync(db => db.PlayoutItems.ExecuteUpdateAsync(
            s => s.SetProperty(p => p.Status, PlayoutStatus.Cancelled), Token));
        Assert.Equal([before, after], (await world.LinesAsync(host)).Select(Id));
        Assert.Equal(HttpStatusCode.NoContent, (await host.PostAsync(world.Path)).StatusCode);
        await world.Host.WithDbAsync(async db => Assert.Equal(2, await db.RundownItems.CountAsync(Token)));
    }

    [Fact]
    public async Task Untouched_screen_finds_its_time_as_lines_are_added()
    {
        await using var world = await World.StartAsync();
        var host = await world.UserAsync("anim@example.test", new Grant(Role.Host, world.Show));
        await world.AddScreenAsync("Écran 7h20", new(2026, 6, 10, 5, 20, 0, TimeSpan.Zero), 10);
        Assert.Equal(HttpStatusCode.NoContent, (await host.PostAsync(world.Path)).StatusCode);
        var screen = Id(Assert.Single(await world.LinesAsync(host)));
        var first = await world.AddAsync(host, Mic("Ouverture", 600));
        var second = await world.AddAsync(host, Mic("Invité", 900));
        var third = await world.AddAsync(host, Mic("Fin", 600));

        var lines = await world.LinesAsync(host);
        Assert.Equal([first, second, screen, third], lines.Select(Id));
        Assert.Equal("2026-06-10T07:25:00+02:00", lines[2].GetProperty("start").GetString());

        // Une ligne passée de l'autre côté de l'écran fige sa place.
        Assert.Equal(HttpStatusCode.NoContent,
            (await host.PostAsync($"/api/rundowns/lines/{third}/move", new { afterId = second })).StatusCode);
        Assert.Equal([first, second, third, screen], (await world.LinesAsync(host)).Select(Id));
    }

    [Fact]
    public async Task Sound_line_takes_its_duration_and_title_from_an_allowed_sound()
    {
        await using var world = await World.StartAsync();
        var host = await world.UserAsync("anim@example.test", new Grant(Role.Host, world.Show));
        var other = await world.Host.AddShowAsync("Nocturne");
        var own = await world.AddSoundAsync(world.Show, "Virgule", 12_400);
        var foreign = await world.AddSoundAsync(other, "Ailleurs", 5_000);

        var sounds = (await host.JsonAsync(world.Path)).GetProperty("sounds");
        Assert.Equal(own, Assert.Single(sounds.EnumerateArray()).GetProperty("id").GetGuid());

        await world.AddAsync(host, new { type = "sound", audioAssetId = own, durationSeconds = 999 });
        var line = Assert.Single(await world.LinesAsync(host));
        Assert.Equal(("Virgule", 12), (line.GetProperty("label").GetString(), line.GetProperty("durationSeconds").GetInt32()));

        var refused = await host.PostAsync(world.Path + "/lines", new { line = new { type = "sound", audioAssetId = foreign } });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("rundown_invalid", await PortalClient.CodeAsync(refused));
        Assert.Equal("rundown_invalid", await PortalClient.CodeAsync(await host.PostAsync(
            world.Path + "/lines", new { line = new { type = "ad_break", label = "Faux écran" } })));
    }

    [Fact]
    public async Task Slot_given_to_another_show_leaves_the_old_rundown_apart()
    {
        await using var world = await World.StartAsync();
        var old = await world.UserAsync("anim@example.test", new Grant(Role.Host, world.Show));
        var other = await world.Host.AddShowAsync("Nocturne");
        var newcomer = await world.UserAsync("nuit@example.test", new Grant(Role.Host, other));
        var line = await world.AddAsync(old, Mic("Ancienne"));
        await world.PublishAsync(world.Slot(other));

        var mine = Assert.Single(
            (await newcomer.JsonAsync("/api/rundowns")).EnumerateArray(),
            s => s.GetProperty("slot").GetProperty("date").GetString() == Date);
        Assert.False(mine.GetProperty("slot").GetProperty("prepared").GetBoolean());
        await world.AddAsync(newcomer, Mic("Nouvelle"));
        Assert.Equal("Nouvelle", Assert.Single(await world.LinesAsync(newcomer)).GetProperty("label").GetString());

        var kept = Assert.Single((await old.JsonAsync("/api/rundowns")).EnumerateArray()).GetProperty("slot");
        Assert.True(kept.GetProperty("orphan").GetBoolean());
        var path = $"/api/rundowns/{Date}/{kept.GetProperty("blockKey").GetGuid()}";
        Assert.Equal(line, Id((await old.JsonAsync(path)).GetProperty("sheet").GetProperty("lines")[0]));
        Assert.Equal(HttpStatusCode.NotFound, (await newcomer.GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task Removed_slot_keeps_the_rundown_and_says_so()
    {
        await using var world = await World.StartAsync();
        var host = await world.UserAsync("anim@example.test", new Grant(Role.Host, world.Show));
        await world.AddAsync(host, Mic("Ouverture"));
        await world.PublishAsync();

        var listed = Assert.Single((await host.JsonAsync("/api/rundowns")).EnumerateArray()).GetProperty("slot");
        var sheet = await host.JsonAsync($"/api/rundowns/{Date}/{listed.GetProperty("blockKey").GetGuid()}");

        Assert.True(sheet.GetProperty("sheet").GetProperty("slot").GetProperty("orphan").GetBoolean());
        Assert.Single(sheet.GetProperty("sheet").GetProperty("lines").EnumerateArray());
        Assert.True(listed.GetProperty("orphan").GetBoolean());
    }

    private static Guid Id(JsonElement line) => line.GetProperty("id").GetGuid();

    private static object Mic(string label, int durationSeconds = 60) =>
        new { type = "mic", label, durationSeconds };

    private sealed class World : IAsyncDisposable
    {
        private readonly Guid _key = Guid.NewGuid();
        private Guid _author;

        private World(PortalHost host, Guid show)
        {
            Host = host;
            Show = show;
        }

        public PortalHost Host { get; }

        public Guid Show { get; }

        public string Path => $"/api/rundowns/{Date}/{_key}";

        public static async Task<World> StartAsync()
        {
            var host = await PortalHost.StartAsync();
            var world = new World(host, await host.AddShowAsync("Matinale"));
            world._author = await host.AddUserAsync(
                "resp@example.test", otp: true, new Grant(Role.StationManager, null));
            await world.PublishAsync(world.Slot(world.Show));
            return world;
        }

        /// <summary>Le créneau du mercredi, donné à cette émission.</summary>
        public TemplateSlot Slot(Guid show) => new()
        {
            StationId = Guid.Empty,
            Key = _key,
            Day = DayOfWeek.Wednesday,
            Time = new(7, 0),
            DurationMinutes = 120,
            Kind = ScheduleKind.Live,
            ShowId = show,
        };

        /// <summary>Publie une nouvelle version de la grille avec ces créneaux.</summary>
        public Task PublishAsync(params TemplateSlot[] slots) => Host.WithDbAsync(async db =>
        {
            var station = await db.Stations.Select(s => s.Id).SingleAsync(Token);
            var number = await db.ScheduleVersions.CountAsync(Token) + 1;
            var version = new ScheduleVersion
            {
                StationId = station,
                AuthorId = _author,
                Status = ScheduleStatus.Published,
                Number = number,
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

        public async Task<Guid> AddAsync(PortalClient client, object line, Guid? after = null)
        {
            // Sans ligne précédente désignée, la nouvelle va à la fin.
            var response = await client.PostAsync(Path + "/lines", new { line, afterId = after });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("id").GetGuid();
        }

        public async Task<List<JsonElement>> LinesAsync(PortalClient client) =>
            [.. (await client.JsonAsync(Path)).GetProperty("sheet").GetProperty("lines").EnumerateArray()];

        public async Task<Guid> AddScreenAsync(string label, DateTimeOffset dueAt, int toleranceMinutes)
        {
            var id = Guid.Empty;
            await Host.WithDbAsync(async db =>
            {
                var item = new PlayoutItem
                {
                    StationId = await db.Stations.Select(s => s.Id).SingleAsync(Token),
                    Source = PlayoutSource.AdBreak,
                    Label = label,
                    DueAt = dueAt,
                    WindowEnd = dueAt.AddMinutes(toleranceMinutes),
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
                id = item.Id;
            });
            return id;
        }

        public async Task<Guid> AddSoundAsync(Guid show, string title, int durationMs)
        {
            var id = Guid.Empty;
            await Host.WithDbAsync(async db =>
            {
                var sound = new AudioAsset
                {
                    StationId = await db.Stations.Select(s => s.Id).SingleAsync(Token),
                    OwnerId = _author,
                    ShowId = show,
                    Kind = AudioKind.Jingle,
                    Title = title,
                    Status = AudioStatus.Ready,
                    DurationMs = durationMs,
                };
                db.AudioAssets.Add(sound);
                await db.SaveChangesAsync(Token);
                id = sound.Id;
            });
            return id;
        }

        public ValueTask DisposeAsync() => Host.DisposeAsync();
    }
}
