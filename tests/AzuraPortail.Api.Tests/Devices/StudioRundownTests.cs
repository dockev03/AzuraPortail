using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Rundowns;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Core.Segments;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Playout;
using AzuraPortail.StudioSimulator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Api.Tests.Devices;

/// <summary>
/// Conducteurs et chroniques au studio (GRI-04, STU-04). On est mercredi 10 juin 2026 à 06:00 à Paris,
/// l'émission passe de 7h à 9h.
/// </summary>
public sealed class StudioRundownTests
{
    private static readonly DateOnly _date = new(2026, 6, 10);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static DateTimeOffset Utc(int hour, int minute) => new(2026, 6, 10, hour, minute, 0, TimeSpan.Zero);

    [Fact]
    public async Task Prepared_rundown_gives_its_lines_in_utc_and_its_free_sounds()
    {
        await using var test = await Test.StartAsync();
        var jingle = await test.AddSoundAsync("Virgule", AudioKind.Jingle, test.Show);
        await test.AddRundownAsync(_date,
            Test.Line(RundownLineType.Sound, "Virgule", jingle.AssetId),
            Test.Line(RundownLineType.Mic, "Bonjour", fixedTime: new(7, 30), toCut: true));

        var day = await test.Studio.RundownsAsync(_date, Token);

        var rundown = Assert.Single(day.Rundowns);
        Assert.Equal(("Matinale", "live", Utc(5, 0), Utc(7, 0), false),
            (rundown.Show, rundown.Kind, rundown.Start, rundown.End, rundown.Orphan));
        Assert.Equal(TimeSpan.Zero, rundown.Start.Offset);
        var first = rundown.Lines[0];
        Assert.Equal((null, jingle.Id, jingle.Sha256), (first.PlanItemId, first.Sound!.Id, first.Sound.Sha256));
        Assert.Equal((Utc(5, 30), true, null), (rundown.Lines[1].FixedAt, rundown.Lines[1].ToCut, rundown.Lines[1].Sound));
        Assert.True(await test.Studio.CopyAsync(first.Sound.Id, first.Sound.Sha256, Token));
        Assert.Empty((await test.Studio.RundownsAsync(_date.AddDays(1), Token)).Rundowns);
    }

    [Fact]
    public async Task Rundown_keeps_its_id_when_its_slot_leaves_the_grid()
    {
        await using var test = await Test.StartAsync();
        await test.AddRundownAsync(_date, Test.Line(RundownLineType.Mic, "Bonjour"));
        var before = Assert.Single((await test.Studio.RundownsAsync(_date, Token)).Rundowns);

        await test.Host.WithDbAsync(db => db.Set<TemplateSlot>().ExecuteDeleteAsync(Token));
        var after = Assert.Single((await test.Studio.RundownsAsync(_date, Token)).Rundowns);

        Assert.True(after.Orphan);
        Assert.NotEqual(before.BlockKey, after.BlockKey);
        Assert.Equal((before.Id, before.Lines[0].Id), (after.Id, after.Lines[0].Id));
    }

    [Fact]
    public async Task Unchanged_rundowns_answer_304()
    {
        await using var test = await Test.StartAsync();
        await test.AddRundownAsync(_date, Test.Line(RundownLineType.Mic, "Bonjour"));
        using var first = await test.Studio.SendAsync(HttpMethod.Get, "rundowns/2026-06-10", Token);

        using var same = await test.Studio.SendAsync(
            HttpMethod.Get, "rundowns/2026-06-10", Token, r => r.Headers.IfNoneMatch.Add(first.Headers.ETag!));
        Assert.Equal(HttpStatusCode.NotModified, same.StatusCode);

        await test.Host.WithDbAsync(db => db.RundownItems.ExecuteUpdateAsync(
            s => s.SetProperty(i => i.Label, "Bonsoir"), Token));
        using var changed = await test.Studio.SendAsync(
            HttpMethod.Get, "rundowns/2026-06-10", Token, r => r.Headers.IfNoneMatch.Add(first.Headers.ETag!));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
    }

    [Fact]
    public async Task Chronicle_goes_through_the_plan_only_and_leaves_with_its_withdrawal()
    {
        await using var test = await Test.StartAsync();
        var sound = await test.AddSoundAsync("Météo", AudioKind.Segment, test.Chronicle, Utc(20, 0));
        await test.AddRundownAsync(_date, Test.Line(RundownLineType.Sound, "Météo", sound.AssetId));

        // Pas encore validée : la ligne est là, sans son, et le fichier reste fermé.
        var line = await test.OnlyLineAsync();
        Assert.Equal((null, null), (line.PlanItemId, line.Sound));
        await test.AssertMediaAsync(sound.Id, HttpStatusCode.NotFound);

        var item = await test.ScheduleAsync(sound, Utc(5, 30));
        line = await test.OnlyLineAsync();
        Assert.Equal((item, null), (line.PlanItemId, line.Sound));
        await test.Studio.SyncPlanAsync(Token);
        var planned = Assert.Single(test.Studio.Plan!.Items);
        Assert.Equal((item, "segment", Utc(20, 0)), (planned.Id, planned.Kind, planned.Media[0].ExpiresAt));
        await test.AssertMediaAsync(sound.Id, HttpStatusCode.OK);

        await test.WithPlanAsync(p => p.CancelAsync(test.StationId, item, Token));
        line = await test.OnlyLineAsync();
        Assert.Equal((null, null), (line.PlanItemId, line.Sound));
        await test.AssertMediaAsync(sound.Id, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Chronicle_planned_twice_in_the_slot_follows_the_time_of_each_line()
    {
        await using var test = await Test.StartAsync();
        var sound = await test.AddSoundAsync("Météo", AudioKind.Segment, test.Chronicle);
        await test.AddRundownAsync(_date,
            Test.Line(RundownLineType.Sound, "Météo", sound.AssetId),
            Test.Line(RundownLineType.Sound, "Météo", sound.AssetId, fixedTime: new(8, 30)));
        var first = await test.ScheduleAsync(sound, Utc(5, 0));
        var second = await test.ScheduleAsync(sound, Utc(6, 30));

        var lines = Assert.Single((await test.Studio.RundownsAsync(_date, Token)).Rundowns).Lines;

        Assert.Equal([first, second], lines.Select(l => l.PlanItemId!.Value));
    }

    [Fact]
    public async Task Chronicle_planned_outside_the_slot_is_not_tied_to_the_rundown()
    {
        await using var test = await Test.StartAsync();
        var sound = await test.AddSoundAsync("Météo", AudioKind.Segment, test.Chronicle);
        await test.AddRundownAsync(_date, Test.Line(RundownLineType.Sound, "Météo", sound.AssetId));
        await test.ScheduleAsync(sound, Utc(12, 0));

        var line = await test.OnlyLineAsync();

        Assert.Equal((null, null), (line.PlanItemId, line.Sound));
    }

    [Fact]
    public async Task Sound_of_a_show_is_free_until_it_expires_but_not_once_placed_as_a_chronicle()
    {
        await using var test = await Test.StartAsync();
        var own = await test.AddSoundAsync("Tapis", AudioKind.Segment, test.Show, Utc(10, 0));
        var placed = await test.AddSoundAsync("Billet", AudioKind.Segment, test.Show);
        await test.ScheduleAsync(placed, Utc(12, 0), test.Show);
        await test.AddRundownAsync(_date,
            Test.Line(RundownLineType.Sound, "Tapis", own.AssetId),
            Test.Line(RundownLineType.Sound, "Billet", placed.AssetId));

        var lines = Assert.Single((await test.Studio.RundownsAsync(_date, Token)).Rundowns).Lines;
        Assert.Equal((own.Id, Utc(10, 0)), (lines[0].Sound!.Id, lines[0].Sound!.ExpiresAt));
        Assert.Null(lines[1].Sound);
        await test.AssertMediaAsync(own.Id, HttpStatusCode.OK);

        test.Host.Time.Now = Utc(10, 0);
        lines = Assert.Single((await test.Studio.RundownsAsync(_date, Token)).Rundowns).Lines;
        Assert.Null(lines[0].Sound);
        await test.AssertMediaAsync(own.Id, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Sound_of_no_offered_rundown_stays_closed()
    {
        await using var test = await Test.StartAsync();
        var unused = await test.AddSoundAsync("Libre", AudioKind.Jingle, null);
        var old = await test.AddSoundAsync("Ancien", AudioKind.Jingle, null);
        await test.AddRundownAsync(_date.AddDays(-7), Test.Line(RundownLineType.Sound, "Ancien", old.AssetId));

        await test.AssertMediaAsync(unused.Id, HttpStatusCode.NotFound);
        await test.AssertMediaAsync(old.Id, HttpStatusCode.NotFound);
        Assert.Empty((await test.Studio.RundownsAsync(_date.AddDays(-7), Token)).Rundowns);
    }

    [Fact]
    public async Task Summer_time_change_keeps_local_hours()
    {
        await using var test = await Test.StartAsync();
        var date = new DateOnly(2026, 10, 28);
        test.Host.Time.Now = new(2026, 10, 27, 12, 0, 0, TimeSpan.Zero);
        await test.AddRundownAsync(date, Test.Line(RundownLineType.Mic, "Bonjour", fixedTime: new(8, 0)));

        var rundown = Assert.Single((await test.Studio.RundownsAsync(date, Token)).Rundowns);

        Assert.Equal((new DateTimeOffset(2026, 10, 28, 6, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 10, 28, 7, 0, 0, TimeSpan.Zero)), (rundown.Start, rundown.Lines[0].FixedAt));
    }

    [Fact]
    public async Task Show_passing_midnight_stays_on_its_starting_date()
    {
        await using var test = await Test.StartAsync(new TimeOnly(23, 0));
        await test.AddRundownAsync(_date, Test.Line(RundownLineType.Mic, "Suite", fixedTime: new(0, 30)));

        var rundown = Assert.Single((await test.Studio.RundownsAsync(_date, Token)).Rundowns);

        Assert.Equal((Utc(21, 0), Utc(23, 0), Utc(22, 30)), (rundown.Start, rundown.End, rundown.Lines[0].FixedAt));
    }

    [Theory]
    [InlineData("encoder", HttpStatusCode.Forbidden)]
    [InlineData("antenna_live", HttpStatusCode.Unauthorized)]
    public async Task Encoder_and_revoked_device_are_kept_out(string kind, HttpStatusCode expected)
    {
        await using var test = await Test.StartAsync(kind: kind);
        if (kind == "antenna_live")
        {
            await test.Host.WithDbAsync(db => db.Devices.ExecuteUpdateAsync(
                s => s.SetProperty(d => d.RevokedAt, test.Host.Time.Now), Token));
        }

        using var response = await test.Studio.SendAsync(HttpMethod.Get, "rundowns/2026-06-10", Token);

        Assert.Equal(expected, response.StatusCode);
    }

    private sealed class Test : IAsyncDisposable
    {
        private readonly Guid _key = Guid.NewGuid();
        private Guid _admin;
        private TimeOnly _time;

        private Test(PortalHost host, StudioClient studio) => (Host, Studio) = (host, studio);

        public PortalHost Host { get; }

        public StudioClient Studio { get; }

        public Guid StationId { get; private set; }

        public Guid Show { get; private set; }

        public Guid Chronicle { get; private set; }

        public static async Task<Test> StartAsync(TimeOnly? time = null, string kind = "antenna_live")
        {
            var host = await PortalHost.StartAsync(configure: services =>
                services.AddSingleton<IAzuraCastPluginClient>(new StudioSyncTests.EmptyPlugin()));
            var (admin, adminId) = await host.AdminAsync();
            var created = await admin.PostAsync("/api/devices", new { name = "Studio 1", kind });
            var code = (await created.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("code").GetString()!;
            var studio = new StudioClient(host.Server.CreateClient());
            await studio.PairAsync(code, "1", Token);
            host.Time.Now = Utc(4, 0);
            var test = new Test(host, studio)
            {
                _admin = adminId,
                _time = time ?? new(7, 0),
                Show = await host.AddShowAsync("Matinale"),
                Chronicle = await host.AddShowAsync("Météo"),
            };
            await host.WithDbAsync(async db =>
            {
                test.StationId = await db.Stations.Select(s => s.Id).SingleAsync(Token);
                await db.Shows.Where(s => s.Id == test.Chronicle)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.Kind, ShowKind.Segment), Token);
                await test.PublishGridAsync(db);
            });
            return test;
        }

        public static RundownItem Line(
            string type, string label, Guid? asset = null, TimeOnly? fixedTime = null, bool toCut = false) => new()
            {
                StationId = Guid.Empty,
                Position = 0,
                Type = type,
                Label = label,
                DurationSeconds = 30,
                AudioAssetId = asset,
                FixedTime = fixedTime,
                ToCut = toCut,
            };

        public async Task AddRundownAsync(DateOnly date, params RundownItem[] lines) => await Host.WithDbAsync(async db =>
        {
            var rundown = new Rundown
            {
                StationId = StationId,
                ShowId = Show,
                Date = date,
                BlockKey = _key,
                Time = _time,
                DurationMinutes = 120,
            };
            db.Rundowns.Add(rundown);
            for (var i = 0; i < lines.Length; i++)
            {
                db.RundownItems.Add(new()
                {
                    StationId = StationId,
                    RundownId = rundown.Id,
                    Position = i,
                    Type = lines[i].Type,
                    Label = lines[i].Label,
                    DurationSeconds = lines[i].DurationSeconds,
                    AudioAssetId = lines[i].AudioAssetId,
                    FixedTime = lines[i].FixedTime,
                    ToCut = lines[i].ToCut,
                });
            }

            await db.SaveChangesAsync(Token);
        });

        public async Task<DayLine> OnlyLineAsync() =>
            Assert.Single(Assert.Single((await Studio.RundownsAsync(_date, Token)).Rundowns).Lines);

        public async Task AssertMediaAsync(Guid id, HttpStatusCode expected)
        {
            using var response = await Studio.SendAsync(HttpMethod.Get, $"media/{id}", Token);
            Assert.Equal(expected, response.StatusCode);
        }

        public async Task<AudioVersion> AddSoundAsync(
            string title, string kind, Guid? show, DateTimeOffset? expiresAt = null)
        {
            var bytes = RandomNumberGenerator.GetBytes(512);
            var asset = new AudioAsset
            {
                StationId = StationId,
                OwnerId = _admin,
                ShowId = show,
                Kind = kind,
                Title = title,
                Status = AudioStatus.Ready,
                ExpiresAt = expiresAt,
            };
            var version = new AudioVersion
            {
                AssetId = asset.Id,
                Number = 1,
                Origin = AudioOrigin.Upload,
                FileId = Guid.CreateVersion7(),
                OriginalName = "son.mp3",
                SizeBytes = bytes.Length,
                Format = "mp3",
                DurationMs = 30_000,
                Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)),
            };
            version.AzuracastMediaId = version.Id.ToString("N");
            await File.WriteAllBytesAsync(
                Host.Services.GetRequiredService<AudioStorage>().SourcePath(version), bytes, Token);
            await Host.WithDbAsync(async db =>
            {
                db.AudioAssets.Add(asset);
                db.AudioVersions.Add(version);
                await db.SaveChangesAsync(Token);
                asset.Retain(version);
                await db.SaveChangesAsync(Token);
            });
            return version;
        }

        /// <summary>Chronique validée et mise au plan à cette heure.</summary>
        public async Task<Guid> ScheduleAsync(AudioVersion sound, DateTimeOffset dueAt, Guid? show = null)
        {
            var id = Guid.Empty;
            await WithPlanAsync(async plan => id = (await plan.PublishAsync(
                StationId,
                new PlayoutRequest(
                    PlayoutSource.Segment, "Chronique", dueAt, dueAt.AddMinutes(15), PlayoutMode.Soft,
                    [new PlayoutSound(sound.AzuracastMediaId!, "Chronique", null, TimeSpan.FromSeconds(30), sound.Id)]),
                Token)).Item.Id);
            await Host.WithDbAsync(async db =>
            {
                db.Segments.Add(new Segment
                {
                    StationId = StationId,
                    ShowId = show ?? Chronicle,
                    AuthorId = _admin,
                    SubmittedById = _admin,
                    AudioAssetId = sound.AssetId,
                    ApprovedVersionId = sound.Id,
                    Title = "Chronique",
                    DueAt = dueAt,
                    WindowEnd = dueAt.AddMinutes(15),
                    Mode = PlayoutMode.Soft,
                    Status = SegmentStatus.Scheduled,
                    PlayoutItemId = id,
                });
                await db.SaveChangesAsync(Token);
            });
            return id;
        }

        public async Task WithPlanAsync(Func<PlayoutPlan, Task> action)
        {
            await using var scope = Host.Services.CreateAsyncScope();
            await action(scope.ServiceProvider.GetRequiredService<PlayoutPlan>());
        }

        public ValueTask DisposeAsync() => Host.DisposeAsync();

        private async Task PublishGridAsync(Infrastructure.Persistence.PortalDbContext db)
        {
            var version = new ScheduleVersion
            {
                StationId = StationId,
                AuthorId = _admin,
                Status = ScheduleStatus.Published,
                Number = 1,
                PublishedAt = Host.Time.Now,
            };
            version.Slots.Add(new()
            {
                StationId = StationId,
                Key = _key,
                Day = DayOfWeek.Wednesday,
                Time = _time,
                DurationMinutes = 120,
                Kind = ScheduleKind.Live,
                ShowId = Show,
            });
            db.ScheduleVersions.Add(version);
            await db.SaveChangesAsync(Token);
        }
    }
}
