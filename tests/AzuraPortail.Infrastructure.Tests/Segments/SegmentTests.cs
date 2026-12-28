using System.Security.Cryptography;
using AzuraPortail.Core;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Accounts;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Segments;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using AzuraPortail.Infrastructure.Plays;
using AzuraPortail.Infrastructure.Segments;
using AzuraPortail.Infrastructure.Tests.AzuraCast;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests.Segments;

/// <summary>Chroniques de bout en bout contre le simulateur. Départ à 12:00 UTC, 14:00 à la station.</summary>
public sealed partial class SegmentTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly DateOnly Today = new(2026, 6, 10);

    private static DateTimeOffset At(int hour, int minute) => new(2026, 6, 10, hour, minute, 0, TimeSpan.Zero);

    [Fact]
    public async Task A_sound_waiting_or_rejected_cannot_be_a_voice_track()
    {
        await using var test = await Test.StartAsync();
        var sound = await test.SoundAsync(test.Author);
        var segment = await test.CreateAsync(test.Author, sound, new(14, 1));

        Assert.Equal(VoiceTrackService.NotApproved, await test.VoiceTrackAsync(test.Author, sound));
        Assert.Null(await test.WithServiceAsync(s => s.RejectAsync(test.Manager, segment.Id, "Non", Token)));
        Assert.Equal(VoiceTrackService.NotApproved, await test.VoiceTrackAsync(test.Author, sound));
        Assert.Null(await test.WithServiceAsync(s => s.WithdrawAsync(test.Author, segment.Id, Token)));
        Assert.Equal(VoiceTrackService.NotApproved, await test.VoiceTrackAsync(test.Author, sound));
    }

    [Fact]
    public async Task Rejecting_a_segment_withdraws_the_voice_tracks_of_its_sound()
    {
        await using var test = await Test.StartAsync();
        var sound = await test.SoundAsync(test.Author);
        Assert.Null(await test.VoiceTrackAsync(test.Author, sound));
        await test.SendVoiceTracksAsync();
        var segment = await test.CreateAsync(test.Author, sound, new(16, 0));

        Assert.Null(await test.WithServiceAsync(s => s.RejectAsync(test.Manager, segment.Id, "Non", Token)));

        Assert.Equal([PlayoutStatus.Cancelled], await test.VoiceItemsAsync());
    }

    [Fact]
    public async Task A_file_changed_since_its_analysis_is_not_sent()
    {
        await using var test = await Test.StartAsync();
        var sound = await test.SoundAsync(test.Author);
        var segment = await test.CreateAsync(test.Author, sound, new(14, 1));
        Assert.Null(await test.ApproveAsync(test.Manager, segment.Id));
        test.ChangeFiles();
        var library = test.Simulator.Station.Read(s => s.Library.All.Count);

        await test.SendAsync();

        Assert.Null((await test.SegmentAsync(segment.Id)).PlayoutItemId);
        Assert.Equal(library, test.Simulator.Station.Read(s => s.Library.All.Count));
    }

    [Fact]
    public async Task Reviewed_segment_is_approved_sent_and_proven()
    {
        await using var test = await Test.StartAsync();
        var sound = await test.SoundAsync(test.Author);
        var segment = await test.CreateAsync(test.Author, sound, new(14, 1));
        Assert.Equal(SegmentStatus.Submitted, segment.Status);
        await test.SendAsync();
        Assert.Null((await test.SegmentAsync(segment.Id)).PlayoutItemId);

        Assert.Null(await test.ApproveAsync(test.Manager, segment.Id));
        await test.SendAsync();

        segment = await test.SegmentAsync(segment.Id);
        Assert.Equal(SegmentStatus.Scheduled, segment.Status);
        var item = await test.ItemAsync(segment.PlayoutItemId!.Value);
        Assert.Equal((PlayoutSource.Segment, At(12, 1), At(12, 16)), (item.Source, item.DueAt, item.WindowEnd));
        var media = Assert.Single(item.Media);
        Assert.Equal(segment.ApprovedVersionId, media.AudioVersionId);
        Assert.Equal("Météo (10/06 14:00)", test.Simulator.Station.Read(s => s.Library.Find(media.MediaRef)!.Title));

        await test.PlayAsync(360);
        Assert.Equal(PlayoutStatus.Aired, (await test.ItemAsync(item.Id)).Status);
    }

    [Fact]
    public async Task Nobody_approves_their_own_sound_except_an_admin_and_it_is_logged()
    {
        await using var test = await Test.StartAsync();
        var managers = await test.CreateAsync(test.Manager, await test.SoundAsync(test.Manager), new(15, 0));
        var admins = await test.CreateAsync(test.Admin, await test.SoundAsync(test.Admin), new(16, 0));

        Assert.Equal(SegmentErrors.SelfApproval, await test.ApproveAsync(test.Manager, managers.Id));
        Assert.Null(await test.ApproveAsync(test.Admin, admins.Id));

        var entry = await test.WithDbAsync(db =>
            db.AuditEntries.SingleAsync(e => e.Action == AuditActions.SegmentApproved, Token));
        Assert.Contains("true", entry.After, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Host_approves_only_when_delegated()
    {
        await using var test = await Test.StartAsync();
        var segment = await test.CreateAsync(test.Author, await test.SoundAsync(test.Author), new(15, 0));

        Assert.Equal(SegmentErrors.NotFound, await test.ApproveAsync(test.Host, segment.Id));
        await test.PolicyAsync(test.Host, null, canApprove: true);

        Assert.Null(await test.ApproveAsync(test.Host, segment.Id));
    }

    [Fact]
    public async Task Changing_the_sound_cancels_the_approval_and_leaves_the_plan()
    {
        await using var test = await Test.StartAsync();
        var sound = await test.SoundAsync(test.Author);
        var segment = await test.CreateAsync(test.Author, sound, new(15, 0));
        await test.ApproveAsync(test.Manager, segment.Id);
        await test.SendAsync();
        var itemId = (await test.SegmentAsync(segment.Id)).PlayoutItemId!.Value;

        await test.NewVersionAsync(test.Author, sound);

        segment = await test.SegmentAsync(segment.Id);
        Assert.Equal((SegmentStatus.Submitted, null, null),
            (segment.Status, segment.ApprovedVersionId, segment.PlayoutItemId));
        Assert.Equal(PlayoutStatus.Cancelled, (await test.ItemAsync(itemId)).Status);
        await test.SendAsync();
        Assert.Null((await test.SegmentAsync(segment.Id)).PlayoutItemId);
        Assert.Equal(2, await test.WithDbAsync(db => db.Notifications.CountAsync(
            n => n.UserId == test.Manager.UserId && n.Type == "segment.submitted", Token)));
    }

    [Fact]
    public async Task Direct_mode_keeps_the_approval_and_replaces_the_sound()
    {
        await using var test = await Test.StartAsync(ReviewMode.Direct);
        var sound = await test.SoundAsync(test.Author);
        var segment = await test.CreateAsync(test.Author, sound, new(15, 0));
        Assert.Equal(SegmentStatus.Approved, segment.Status);
        await test.SendAsync();
        var itemId = (await test.SegmentAsync(segment.Id)).PlayoutItemId!.Value;
        var first = Assert.Single((await test.ItemAsync(itemId)).Media);

        var version = await test.NewVersionAsync(test.Author, sound);
        Assert.Equal(SegmentStatus.Approved, (await test.SegmentAsync(segment.Id)).Status);
        await test.SendAsync();

        var replaced = Assert.Single((await test.ItemAsync(itemId)).Media);
        Assert.Equal(version, replaced.AudioVersionId);
        Assert.NotEqual(first.MediaRef, replaced.MediaRef);
        Assert.Equal(SegmentStatus.Scheduled, (await test.SegmentAsync(segment.Id)).Status);
    }

    [Fact]
    public async Task Exception_of_a_person_overrides_the_show()
    {
        await using var test = await Test.StartAsync();
        await test.PolicyAsync(test.Author, ReviewMode.Direct, canApprove: false);

        var segment = await test.CreateAsync(test.Author, await test.SoundAsync(test.Author), new(15, 0));

        Assert.Equal(SegmentStatus.Approved, segment.Status);
    }

    [Fact]
    public async Task Conflict_with_an_ad_break_or_another_segment_is_reported_with_free_times()
    {
        await using var test = await Test.StartAsync();
        await test.PublishAdBreakAsync(At(13, 0));
        var first = test.Request(await test.SoundAsync(test.Author), new(15, 0)) with { AcceptConflict = true };
        var other = (await test.WithServiceAsync(s => s.CreateAsync(test.Author, first, Token))).Value!;
        var sound = await test.SoundAsync(test.Author, "Flash");

        var request = test.Request(sound, new(15, 0));
        var check = (await test.WithServiceAsync(s => s.CheckAsync(test.Author, request, null, Token))).Value!;
        var (error, _) = await test.WithServiceAsync(s => s.CreateAsync(test.Author, request, Token));

        var twice = await test.WithServiceAsync(s => s.CreateAsync(
            test.Author, first with { AcceptConflict = true }, Token));
        Assert.Equal(SegmentErrors.SameSound, twice.Error);
        // L'auteur voit le titre de sa chronique, pas le nom de l'écran.
        Assert.Equal([null, other.Title], check.Conflicts.Select(c => c.Label).Order(StringComparer.Ordinal));
        Assert.Equal(At(12, 59), check.FreeTimes[0]);
        Assert.Equal(SegmentErrors.Conflict, error);
        Assert.NotNull((await test.WithServiceAsync(
            s => s.CreateAsync(test.Author, request with { AcceptConflict = true }, Token))).Value);
    }

    [Theory]
    [InlineData("2027-03-28", "02:30", "2027-03-28T01:00:00Z", LocalTimeAdjustment.ShiftedAfterGap)]
    [InlineData("2026-10-25", "02:30", "2026-10-25T00:30:00Z", LocalTimeAdjustment.FirstOfRepeated)]
    [InlineData("2026-10-25", "03:30", "2026-10-25T02:30:00Z", LocalTimeAdjustment.None)]
    public async Task Time_changes_are_applied(string date, string time, string utc, LocalTimeAdjustment adjustment)
    {
        await using var test = await Test.StartAsync();
        var request = test.Request(await test.SoundAsync(test.Author), TimeOnly.Parse(time, null)) with
        {
            Date = DateOnly.Parse(date, null),
        };

        var check = (await test.WithServiceAsync(s => s.CheckAsync(test.Author, request, null, Token))).Value!;

        Assert.Equal((DateTimeOffset.Parse(utc, null), adjustment), (check.DueAt, check.Adjustment));
    }

    [Fact]
    public async Task Strict_time_needs_a_manager_unless_the_slot_sets_it()
    {
        await using var test = await Test.StartAsync();
        var sound = await test.SoundAsync(test.Author);
        var strict = test.Request(sound, new(15, 0)) with { Mode = PlayoutMode.Strict };
        var slot = await test.SlotAsync(new(16, 0), PlayoutMode.Strict, tolerance: 5);

        var refused = await test.WithServiceAsync(s => s.CreateAsync(test.Author, strict, Token));
        var fromSlot = await test.WithServiceAsync(
            s => s.CreateAsync(test.Author, test.Request(sound, new(16, 0)) with { SlotId = slot }, Token));
        var wrongHour = await test.WithServiceAsync(
            s => s.CreateAsync(test.Author, test.Request(sound, new(17, 0)) with { SlotId = slot }, Token));

        Assert.Equal(SegmentErrors.StrictForbidden, refused.Error);
        Assert.Equal((PlayoutMode.Strict, At(14, 5)), (fromSlot.Value!.Mode, fromSlot.Value.WindowEnd));
        Assert.Equal(SegmentErrors.Invalid, wrongHour.Error);
    }

    [Fact]
    public async Task Rejection_needs_a_reason_and_can_be_corrected()
    {
        await using var test = await Test.StartAsync();
        var sound = await test.SoundAsync(test.Author);
        var segment = await test.CreateAsync(test.Author, sound, new(15, 0));

        var empty = await test.WithServiceAsync(s => s.RejectAsync(test.Manager, segment.Id, "  ", Token));
        Assert.Null(await test.WithServiceAsync(s => s.RejectAsync(test.Manager, segment.Id, "Trop long", Token)));
        var (error, corrected) = await test.WithServiceAsync(
            s => s.UpdateAsync(test.Author, segment.Id, test.Request(sound, new(15, 0)), Token));

        Assert.Equal(SegmentErrors.ReasonRequired, empty);
        Assert.Null(error);
        Assert.Equal((SegmentStatus.Submitted, null), (corrected!.Status, corrected.RejectionReason));
    }

    [Fact]
    public async Task Approved_segment_waits_while_azuracast_is_down()
    {
        await using var test = await Test.StartAsync(ReviewMode.Direct);
        var segment = await test.CreateAsync(test.Author, await test.SoundAsync(test.Author), new(15, 0));
        test.Simulator.Failure.Status = 503;

        await test.SendAsync();
        Assert.Equal(SegmentStatus.Approved, (await test.SegmentAsync(segment.Id)).Status);
        test.Simulator.Failure.Status = null;
        await test.SendAsync();

        Assert.Equal(SegmentStatus.Scheduled, (await test.SegmentAsync(segment.Id)).Status);
    }

    [Fact]
    public async Task Moving_or_withdrawing_removes_the_old_time_from_the_plan()
    {
        await using var test = await Test.StartAsync(ReviewMode.Direct);
        var sound = await test.SoundAsync(test.Author);
        var segment = await test.CreateAsync(test.Author, sound, new(15, 0));
        await test.SendAsync();
        var first = (await test.SegmentAsync(segment.Id)).PlayoutItemId!.Value;

        await test.WithServiceAsync(
            s => s.UpdateAsync(test.Author, segment.Id, test.Request(sound, new(16, 0)), Token));
        await test.SendAsync();
        var second = (await test.SegmentAsync(segment.Id)).PlayoutItemId!.Value;
        Assert.Null(await test.WithServiceAsync(s => s.WithdrawAsync(test.Manager, segment.Id, Token)));

        Assert.Equal(PlayoutStatus.Cancelled, (await test.ItemAsync(first)).Status);
        Assert.Equal(PlayoutStatus.Cancelled, (await test.ItemAsync(second)).Status);
        Assert.Equal(SegmentStatus.Withdrawn, (await test.SegmentAsync(segment.Id)).Status);
    }

    [Fact]
    public async Task Removed_sound_withdraws_its_coming_segments()
    {
        await using var test = await Test.StartAsync();
        var sound = await test.SoundAsync(test.Author);
        var segment = await test.CreateAsync(test.Author, sound, new(15, 0));

        await test.WithServiceAsync(async s =>
        {
            await s.SoundRemovedAsync(test.Author, sound, Token);
            return 0;
        });

        Assert.Equal(SegmentStatus.Withdrawn, (await test.SegmentAsync(segment.Id)).Status);
    }

    private sealed partial class Test : IAsyncDisposable
    {
        private readonly JobTestHost _host;
        private readonly string _audio;
        private Guid _station;
        private Guid _show;

        private Test(JobTestHost host, SimulatorHost simulator, string audio) =>
            (_host, Simulator, _audio) = (host, simulator, audio);

        public SimulatorHost Simulator { get; }

        public SegmentActor Author { get; private set; } = null!;

        public SegmentActor Manager { get; private set; } = null!;

        public SegmentActor Host { get; private set; } = null!;

        public SegmentActor Admin { get; private set; } = null!;

        public static async Task<Test> StartAsync(string reviewMode = ReviewMode.Review)
        {
            var simulator = new SimulatorHost();
            simulator.Start();
            var audio = Path.Combine(Path.GetTempPath(), $"azuraportail-{Guid.NewGuid():N}");
            var host = await JobTestHost.StartAsync(configure: services => services
                .AddSingleton(simulator.Plugin)
                .AddSingleton(simulator.Native)
                .PostConfigure<AudioOptions>(options => options.Path = audio));
            var test = new Test(host, simulator, audio);
            var station = new Station { Name = "Radio", TimeZone = "Europe/Paris", Language = "fr" };
            var show = new Show
            {
                StationId = station.Id,
                Name = "Météo",
                Kind = ShowKind.Segment,
                ReviewMode = reviewMode,
            };
            (test._station, test._show) = (station.Id, show.Id);
            await test.WithDbAsync(async db =>
            {
                db.Stations.Add(station);
                db.Shows.Add(show);
                test.Author = Add(db, station, "author", Role.Contributor, show.Id);
                test.Host = Add(db, station, "host", Role.Host, show.Id);
                test.Manager = Add(db, station, "manager", Role.StationManager, null);
                test.Admin = Add(db, station, "admin", Role.Admin, null);
                return await db.SaveChangesAsync(Token);
            });
            return test;
        }

        private static SegmentActor Add(PortalDbContext db, Station station, string name, Role role, Guid? show)
        {
            var user = new AppUser { StationId = station.Id, Email = $"{name}@radio.test", Name = name };
            user.Grants.Add(new RoleGrant { StationId = station.Id, UserId = user.Id, Role = role, ShowId = show });
            db.Users.Add(user);
            return new SegmentActor(user.Id, new EffectiveRights([new Grant(role, show)], otpActive: true));
        }

        /// <summary>Son vérifié de 30 s. Le simulateur ne lit pas le contenu.</summary>
        public async Task<Guid> SoundAsync(SegmentActor owner, string title = "Météo")
        {
            var asset = new AudioAsset
            {
                StationId = _station,
                OwnerId = owner.UserId,
                ShowId = _show,
                Kind = AudioKind.Segment,
                Title = title,
                Status = AudioStatus.Ready,
            };
            await WithDbAsync(async db =>
            {
                db.AudioAssets.Add(asset);
                await db.SaveChangesAsync(Token);
                var version = Version(asset.Id, 1);
                db.AudioVersions.Add(version);
                await db.SaveChangesAsync(Token);
                asset.Retain(version);
                return await db.SaveChangesAsync(Token);
            });
            return asset.Id;
        }

        private AudioVersion Version(Guid assetId, int number)
        {
            var version = new AudioVersion
            {
                Sha256 = Convert.ToHexStringLower(SHA256.HashData(new byte[100])),
                AssetId = assetId,
                Number = number,
                Origin = AudioOrigin.Upload,
                FileId = Guid.CreateVersion7(),
                OriginalName = "meteo.mp3",
                SizeBytes = 100,
                Format = "mp3",
                DurationMs = 30_000,
            };
            var originals = Directory.CreateDirectory(Path.Combine(_audio, "originals"));
            File.WriteAllBytes(Path.Combine(originals.FullName, version.FileId.ToString("N")), new byte[100]);
            return version;
        }

        public Task<string?> VoiceTrackAsync(SegmentActor actor, Guid soundId) => _host.WithScopeAsync(
            async services => (await services.GetRequiredService<VoiceTrackService>().CreateAsync(
                actor, new VoiceTrackRequest(soundId, Today, new TimeOnly(15, 0), Today, null), Token)).Error);

        public Task SendVoiceTracksAsync() => HandleAsync(SendVoiceTracks.Type);

        public Task<List<string>> VoiceItemsAsync() => WithDbAsync(db =>
            db.PlayoutItems.Where(i => i.Source == PlayoutSource.VoiceTrack).Select(i => i.Status).ToListAsync(Token));

        public void ChangeFiles()
        {
            foreach (var path in Directory.EnumerateFiles(Path.Combine(_audio, "originals")))
            {
                File.WriteAllBytes(path, [.. Enumerable.Repeat((byte)1, 100)]);
            }
        }

        /// <summary>Nouvelle version retenue, comme le fait la route du portail.</summary>
        public Task<Guid> NewVersionAsync(SegmentActor actor, Guid soundId) => _host.WithScopeAsync(async services =>
        {
            var db = services.GetRequiredService<PortalDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync(Token);
            var asset = await db.AudioAssets.SingleAsync(a => a.Id == soundId, Token);
            var version = Version(asset.Id, 2);
            db.AudioVersions.Add(version);
            await db.SaveChangesAsync(Token);
            asset.Retain(version);
            await db.SaveChangesAsync(Token);
            await services.GetRequiredService<SegmentService>().SoundChangedAsync(actor, asset, Token);
            await transaction.CommitAsync(Token);
            return version.Id;
        });

        public SegmentRequest Request(Guid sound, TimeOnly time) => new(_show, sound, Today, time);

        public async Task<Segment> CreateAsync(SegmentActor actor, Guid sound, TimeOnly time)
        {
            var (error, segment) = await WithServiceAsync(
                s => s.CreateAsync(actor, Request(sound, time), Token));
            Assert.Null(error);
            return segment!;
        }

        public async Task<string?> ApproveAsync(SegmentActor actor, Guid id)
        {
            var version = await WithDbAsync(db => db.Segments.Where(s => s.Id == id)
                .Join(db.AudioAssets, s => s.AudioAssetId, a => a.Id, (_, a) => a.CurrentVersionId)
                .SingleAsync(Token));
            return await WithServiceAsync(s => s.ApproveAsync(actor, id, version!.Value, Token));
        }

        public Task<T> WithServiceAsync<T>(Func<SegmentService, Task<T>> action) =>
            _host.WithScopeAsync(services => action(services.GetRequiredService<SegmentService>()));

        public Task<T> WithDbAsync<T>(Func<PortalDbContext, Task<T>> action) =>
            _host.WithScopeAsync(services => action(services.GetRequiredService<PortalDbContext>()));

        public Task PolicyAsync(SegmentActor actor, string? mode, bool canApprove) => WithDbAsync(db =>
        {
            db.ShowMemberPolicies.Add(new ShowMemberPolicy
            {
                StationId = _station,
                ShowId = _show,
                UserId = actor.UserId,
                ReviewMode = mode,
                CanApprove = canApprove,
            });
            return db.SaveChangesAsync(Token);
        });

        public async Task<Guid> SlotAsync(TimeOnly time, string mode, int tolerance, DayOfWeek? day = null)
        {
            var slot = new SegmentSlot
            {
                StationId = _station,
                ShowId = _show,
                Days = SegmentSlot.Mask([day ?? Today.DayOfWeek]),
                Time = time,
                ToleranceMinutes = tolerance,
                Mode = mode,
            };
            await WithDbAsync(db =>
            {
                db.SegmentSlots.Add(slot);
                return db.SaveChangesAsync(Token);
            });
            return slot.Id;
        }

        public Task PublishAdBreakAsync(DateTimeOffset dueAt) => _host.WithScopeAsync(services => services
            .GetRequiredService<PlayoutPlan>()
            .PublishAsync(_station, new PlayoutRequest(
                PlayoutSource.AdBreak, "Écran", dueAt, dueAt.AddMinutes(15), PlayoutMode.Soft,
                [new(Simulator.AddSound("pub"), "pub", null, TimeSpan.FromSeconds(30))]), Token));

        private Task HandleAsync(string type) => _host.WithScopeAsync(async services =>
        {
            await services.GetRequiredKeyedService<IJobHandler>(type)
                .HandleAsync(new Job { Type = type, Payload = "{}" }, Token);
            return 0;
        });

        /// <summary>L'envoi des chroniques puis celui du plan, comme le worker.</summary>
        public async Task SendAsync()
        {
            await HandleAsync(SendSegments.Type);
            await HandleAsync(PlanPusher.Type);
        }

        /// <summary>Avance par pas de 30 s, avec la collecte et le jugement.</summary>
        public async Task PlayAsync(int seconds)
        {
            for (var elapsed = 0; elapsed < seconds; elapsed += 30)
            {
                _host.Time.Now = Simulator.Time.Now = _host.Time.Now.AddSeconds(30);
                await HandleAsync(PlayCollector.Type);
                await HandleAsync(PlanSettler.Type);
            }
        }

        public Task<Segment> SegmentAsync(Guid id) =>
            WithDbAsync(db => db.Segments.AsNoTracking().SingleAsync(s => s.Id == id, Token));

        public Task<PlayoutItem> ItemAsync(Guid id) => WithDbAsync(db => db.PlayoutItems.AsNoTracking()
            .Include(i => i.Media).SingleAsync(i => i.Id == id, Token));

        public async ValueTask DisposeAsync()
        {
            await _host.DisposeAsync();
            await Simulator.DisposeAsync();
            if (Directory.Exists(_audio))
            {
                Directory.Delete(_audio, recursive: true);
            }
        }
    }
}
