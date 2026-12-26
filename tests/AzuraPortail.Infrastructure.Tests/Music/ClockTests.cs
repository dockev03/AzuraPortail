using AzuraCastSimulator;
using AzuraPortail.Core;
using AzuraPortail.Core.Accounts;
using AzuraPortail.Core.Music;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Plays;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Music;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using AzuraPortail.Infrastructure.Plays;
using AzuraPortail.Infrastructure.Tests.AzuraCast;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests.Music;

/// <summary>MUS-04 : de la grille publiée à l'antenne du simulateur, et ce qui refait une heure déjà faite.</summary>
public sealed class ClockTests : IAsyncLifetime
{
    /// <summary>Mercredi 10 juin 2026, 14 h à Paris.</summary>
    private static readonly DateTimeOffset _now = new(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);

    private readonly SimulatorHost _sim = new();
    private JobTestHost _host = null!;
    private Guid _stationId;
    private Guid _userId;
    private Guid _gold;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sim.Start();
        _host = await JobTestHost.StartAsync(configure: services => services
            .AddSingleton(_sim.Plugin).AddSingleton(_sim.Native));
        await _host.WithDbAsync(async db =>
        {
            var station = new Station { Name = "Radio", TimeZone = "Europe/Paris", Language = "fr" };
            var user = new AppUser { StationId = station.Id, Email = "a@example.test", Name = "A" };
            var gold = new MusicCategory { StationId = station.Id, Name = "Gold" };
            db.AddRange(station, user, gold);
            await db.SaveChangesAsync(Token);
            (_stationId, _userId, _gold) = (station.Id, user.Id, gold.Id);
        });
    }

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        await _sim.DisposeAsync();
    }

    [Fact]
    public async Task Without_a_clock_nothing_is_planned()
    {
        await TracksAsync(5);
        await GenerateAsync();
        Assert.Empty(await HoursAsync());

        await PublishAsync(null, Block(14, 60, clock: null));
        await GenerateAsync();
        Assert.Empty(await HoursAsync());
        Assert.False(await _host.WithScopeAsync(s =>
            s.GetRequiredService<PortalDbContext>().PlayoutItems.AnyAsync(Token)));
    }

    [Fact]
    public async Task The_published_grid_is_filled_for_48_hours_and_stays_stable()
    {
        await TracksAsync(60);
        await PublishAsync(await ClockAsync(), Block(0, 1440));
        await GenerateAsync();

        var hours = await HoursAsync();
        Assert.Equal(48, hours.Count);
        Assert.Equal(_now, hours[0].StartsAt);
        Assert.All(hours, h => Assert.Equal(2, h.Picks.Count(p => p.Reserve)));

        var items = await ItemsAsync();
        Assert.Equal(hours.Sum(h => h.Picks.Count), items.Count);
        var hour = hours[3];
        var own = items.Where(i => hour.Picks.Exists(p => p.PlayoutItemId == i.Id)).OrderBy(i => i.DueAt).ToList();
        Assert.Equal((hour.StartsAt, hour.StartsAt.AddSeconds(1)), (own[0].DueAt, own[1].DueAt));
        Assert.All(own, i => Assert.Equal((hour.EndsAt.AddSeconds(-1), 20), (i.WindowEnd, i.Priority)));

        await GenerateAsync();
        Assert.Equal(Picks(hours), Picks(await HoursAsync()));
        Assert.Equal(items.Count, (await ItemsAsync()).Count);
        Assert.False(await _host.WithScopeAsync(s =>
            s.GetRequiredService<PortalDbContext>().StudioAlerts.AnyAsync(Token)));
    }

    [Fact]
    public async Task Clock_titles_reach_the_air_in_order_then_the_autodj_takes_over()
    {
        await TracksAsync(6, seconds: 120);
        await PublishAsync(await ClockAsync(), Block(15, 15)); // 13 h UTC, un quart d'heure.
        await GenerateAsync();
        await RunAsync(PlanPusher.Type);
        Assert.True((await _sim.Plugin.GetHealthAsync(Token)).PlanRevision > 0);

        await AdvanceAsync(100 * 60);
        var hour = Assert.Single(await HoursAsync(all: true));
        var plays = await PlaysAsync();
        var planned = plays.Where(p => p.PlanItemId is not null).ToList();
        Assert.InRange(planned.Count, 5, 8); // Le titre en cours à 15 h finit d'abord.
        Assert.Equal(
            hour.Picks.OrderBy(p => p.Position).Take(planned.Count).Select(p => p.PlayoutItemId),
            planned.Select(p => p.PlanItemId));
        Assert.Contains(plays, p => p.PlanItemId is null && p.StartedAt > planned[^1].StartedAt);

        // Aucun blanc, et une réserve non jouée n'est pas un manqué.
        Assert.All(plays.Zip(plays.Skip(1)), p => Assert.Equal(p.First.EndedAt, p.Second.StartedAt));
        var statuses = (await ItemsAsync(all: true)).Select(i => i.Status).ToList();
        Assert.Equal(planned.Count, statuses.Count(s => s == PlayoutStatus.Aired));
        Assert.DoesNotContain(PlayoutStatus.Missed, statuses);
        Assert.Contains(PlayoutStatus.Cancelled, statuses);
    }

    /// <summary>MUS-06 : l'heure se remplit, et se prouve, sur la durée entendue.</summary>
    [Fact]
    public async Task Cue_points_shorten_the_planned_titles_and_their_proof()
    {
        await TracksAsync(12, seconds: 120);
        _sim.Station.Read(s =>
        {
            foreach (var media in s.Library.All.Where(m => m.Path.StartsWith("musique/clock-", StringComparison.Ordinal)).ToList())
            {
                s.Library.SetCues(media.Id, new Dictionary<string, double?> { ["cue_in"] = 10, ["cross_start_next"] = 70 });
            }

            return true;
        });
        await _host.WithDbAsync(db => db.Tracks.ExecuteUpdateAsync(
            set => set.SetProperty(t => t.CueInMs, 10_000).SetProperty(t => t.StartNextMs, 70_000), Token));
        await PublishAsync(await ClockAsync(), Block(15, 15));
        await GenerateAsync();
        await _host.WithDbAsync(async db => Assert.All(
            await db.PlayoutItems.SelectMany(i => i.Media).ToListAsync(Token), m => Assert.Equal(60_000, m.DurationMs)));
        Assert.InRange(Assert.Single(await HoursAsync()).Picks.Count(p => !p.Reserve), 11, 15);
        await RunAsync(PlanPusher.Type);

        await AdvanceAsync(100 * 60);

        var statuses = (await ItemsAsync(all: true)).Select(i => i.Status).ToList();
        Assert.True(statuses.Count(s => s == PlayoutStatus.Aired) >= 10);
        Assert.DoesNotContain(PlayoutStatus.Partial, statuses);
    }

    [Fact]
    public async Task A_silent_plugin_leaves_the_autodj_on_air()
    {
        await TracksAsync(6);
        await PublishAsync(await ClockAsync(), Block(14, 120));
        _sim.Failure.Status = 503;
        await GenerateAsync();
        await RunAsync(PlanPusher.Type);
        _sim.Failure.Status = null;

        await AdvanceAsync(1200);
        var plays = await PlaysAsync();
        Assert.True(plays.Count >= 4);
        Assert.All(plays, p => Assert.Null(p.PlanItemId));
    }

    [Fact]
    public async Task A_title_played_live_moves_out_of_the_next_hours()
    {
        await TracksAsync(60);
        await PublishAsync(await ClockAsync(), Block(16, 120));
        await GenerateAsync();
        var before = await HoursAsync();
        var gone = before[0].Picks.OrderBy(p => p.Position).ElementAt(2);
        await _host.WithDbAsync(async db =>
        {
            db.Plays.Add(new Play
            {
                StationId = _stationId,
                EventId = "live",
                Origin = PlayOrigin.Studio,
                StartedAt = _now,
                EndedAt = _now.AddMinutes(3),
                MediaRef = gone.MediaRef,
            });
            await db.SaveChangesAsync(Token);
        });

        await GenerateAsync();
        var after = await HoursAsync();
        Assert.DoesNotContain(after.SelectMany(h => h.Picks), p => p.TrackId == gone.TrackId);
        // Seul cet emplacement a changé, et son ancien élément est annulé.
        Assert.Single(before[0].Picks.OrderBy(p => p.Position).Zip(after[0].Picks.OrderBy(p => p.Position)),
            p => p.First.MediaRef != p.Second.MediaRef);
        Assert.Equal(PlayoutStatus.Cancelled,
            (await ItemsAsync(all: true)).Single(i => i.Id == gone.PlayoutItemId).Status);
    }

    [Fact]
    public async Task Retired_titles_and_changed_rules_are_followed()
    {
        await TracksAsync(60);
        await PublishAsync(await ClockAsync(), Block(16, 60));
        await GenerateAsync();
        var pick = Assert.Single(await HoursAsync()).Picks.Single(p => p.Position == 4);
        await _host.WithDbAsync(db => db.Tracks.Where(t => t.Id == pick.TrackId)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.RetiredAt, _now), Token));
        await GenerateAsync();
        var hour = Assert.Single(await HoursAsync());
        Assert.NotEqual(pick.TrackId, hour.Picks.Single(p => p.Position == 4).TrackId);

        var fingerprint = hour.Fingerprint;
        Assert.Null(await EditAsync(e => e.SaveRulesAsync(_stationId, 60, 0, 0, Token)));
        await GenerateAsync();
        Assert.NotEqual(fingerprint, Assert.Single(await HoursAsync()).Fingerprint);
    }

    [Fact]
    public async Task An_hour_close_to_the_air_is_left_alone()
    {
        await TracksAsync(60);
        await PublishAsync(await ClockAsync(), Block(15, 60));
        await GenerateAsync();
        var before = Picks(await HoursAsync());
        var pick = Assert.Single(await HoursAsync()).Picks[0];
        _host.Time.Now = _sim.Time.Now = _now.AddMinutes(31);

        Assert.Null(await EditAsync(e => e.SaveRulesAsync(_stationId, 0, 0, 0, Token)));
        await GenerateAsync();

        Assert.Equal(before, Picks(await HoursAsync()));
        Assert.Equal(ClockErrors.TooLate,
            await PlanAsync(p => p.PinAsync(_stationId, pick.Id, pick.TrackId!.Value, Token)));
    }

    [Fact]
    public async Task A_pinned_title_survives_and_only_it_changes()
    {
        await TracksAsync(60);
        await PublishAsync(await ClockAsync(), Block(16, 60));
        await GenerateAsync();
        var before = Assert.Single(await HoursAsync());
        var spare = await SpareAsync(before);
        var target = before.Picks.Single(p => p.Position == 5);

        Assert.Null(await PlanAsync(p => p.PinAsync(_stationId, target.Id, spare, Token)));
        Assert.Null(await PlanAsync(p => p.RegenerateAsync(_stationId, before.Id, Token)));
        await GenerateAsync();

        var after = Assert.Single(await HoursAsync());
        var pinned = after.Picks.Single(p => p.Position == 5);
        Assert.Equal((spare, true, false), (pinned.TrackId!.Value, pinned.Pinned, pinned.PinLost));

        // Retiré d'AzuraCast : remplacé, et signalé.
        await _host.WithDbAsync(db => db.Tracks.Where(t => t.Id == spare)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.RetiredAt, _now), Token));
        await GenerateAsync();
        var lost = Assert.Single(await HoursAsync()).Picks.Single(p => p.Position == 5);
        Assert.Equal((false, true), (lost.Pinned, lost.PinLost));
        Assert.NotNull(lost.TrackId);
    }

    [Fact]
    public async Task The_titles_a_pin_would_repeat_are_chosen_again()
    {
        await TracksAsync(120);
        await PublishAsync(await ClockAsync(), Block(16, 120));
        await GenerateAsync();
        var before = await HoursAsync();
        var target = before[0].Picks.Single(p => p.Position == 5);
        var wanted = before[1].Picks.Single(p => p.Position == 3);

        Assert.Null(await PlanAsync(p => p.PinAsync(_stationId, target.Id, wanted.TrackId!.Value, Token)));

        var after = await HoursAsync();
        Assert.Equal(target.Id, Assert.Single(
            after.SelectMany(h => h.Picks), p => p.TrackId == wanted.TrackId).Id);
        Assert.All(after.SelectMany(h => h.Picks), p => Assert.Equal(Relaxation.None, p.Relaxed));
        Assert.Equal(2, Picks(before).Except(Picks(after)).Count());
    }

    [Fact]
    public async Task A_preview_ignores_what_it_would_replace_and_saves_nothing()
    {
        await TracksAsync(60);
        var clock = await ClockAsync();
        await PublishAsync(clock, Block(15, 120));
        await GenerateAsync();
        var before = Picks(await HoursAsync());

        var preview = await _host.WithScopeAsync(s =>
            s.GetRequiredService<ClockPlanner>().PreviewAsync(_stationId, clock, Token));

        Assert.All(preview!.Value.Picks, p => Assert.Equal((Relaxation.None, 60), (p.Relaxed, p.Eligible + p.Position)));
        Assert.Equal(before, Picks(await HoursAsync()));
    }

    [Fact]
    public async Task A_pin_is_refused_when_forbidden_or_repeated()
    {
        await TracksAsync(60);
        await PublishAsync(await ClockAsync(), Block(16, 60));
        await GenerateAsync();
        var hour = Assert.Single(await HoursAsync());
        var (target, next) = (hour.Picks.Single(p => p.Position == 5), hour.Picks.Single(p => p.Position == 6));
        var spare = await SpareAsync(hour);
        Assert.Null(await EditAsync(e => e.SaveForbiddenAsync(
            spare, [new(QuotaSlot.AllDays, new(16, 0), new(17, 0))], Token)));

        Assert.Equal(ClockErrors.TrackForbidden,
            await PlanAsync(p => p.PinAsync(_stationId, target.Id, spare, Token)));
        Assert.Equal(ClockErrors.TrackRepeated,
            await PlanAsync(p => p.PinAsync(_stationId, target.Id, next.TrackId!.Value, Token)));
        Assert.Equal(ClockErrors.TrackUnavailable,
            await PlanAsync(p => p.PinAsync(_stationId, target.Id, Guid.CreateVersion7(), Token)));
    }

    [Fact]
    public async Task A_published_change_replaces_the_hours()
    {
        await TracksAsync(60);
        var clock = await ClockAsync();
        await PublishAsync(clock, Block(16, 60));
        await GenerateAsync();
        var old = Assert.Single(await HoursAsync());

        await PublishAsync(clock, Block(18, 90));
        await GenerateAsync();
        Assert.Equal([60d, 30d], (await HoursAsync()).Select(h => (h.EndsAt - h.StartsAt).TotalMinutes));
        var ids = old.Picks.Select(p => p.PlayoutItemId).ToList();
        Assert.All(
            (await ItemsAsync(all: true)).Where(i => ids.Contains(i.Id)),
            i => Assert.Equal(PlayoutStatus.Cancelled, i.Status));
    }

    [Fact]
    public async Task Breaks_shorten_the_hour()
    {
        await TracksAsync(60);
        await PublishAsync(await ClockAsync(), Block(16, 60));
        await GenerateAsync();
        var before = Assert.Single(await HoursAsync()).Picks.Count;
        var due = new DateTimeOffset(2026, 6, 10, 14, 20, 0, TimeSpan.Zero);
        var sound = new PlayoutSound(_sim.AddSound("pub", 600), "Pub", null, TimeSpan.FromMinutes(10));
        await _host.WithScopeAsync(async s => await s.GetRequiredService<PlayoutPlan>().PublishAsync(
            _stationId, new(PlayoutSource.AdBreak, "Écran", due, due.AddMinutes(15), PlayoutMode.Soft, [sound]), Token));

        await GenerateAsync();
        var after = Assert.Single(await HoursAsync());
        Assert.Equal(600, after.InterruptionSeconds);
        Assert.InRange(after.Picks.Count, before - 4, before - 2);
    }

    [Theory]
    [InlineData("2026-03-28T23:30:00Z", 23)] // Passage à l'heure d'été.
    [InlineData("2026-10-24T22:30:00Z", 25)]
    public async Task A_clock_change_day_has_its_real_number_of_hours(string now, int hours)
    {
        _host.Time.Now = _sim.Time.Now = DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture);
        await TracksAsync(30);
        await PublishAsync(await ClockAsync(), new SlotContent(
            Guid.CreateVersion7(), DayOfWeek.Sunday, new(0, 0), 1440, ScheduleKind.Music));
        await GenerateAsync();

        Assert.Equal(hours, (await HoursAsync()).Count);
    }

    [Fact]
    public async Task A_clock_in_the_grid_cannot_be_deleted()
    {
        var used = await ClockAsync();
        await PublishAsync(used, Block(16, 60));
        Assert.Equal(ClockErrors.InUse, await EditAsync(e => e.DeleteAsync(used, Token)));
        var spare = await ClockAsync("Autre");
        Assert.Null(await EditAsync(e => e.DeleteAsync(spare, Token)));
    }

    [Fact]
    public async Task The_forecast_follows_the_clock()
    {
        await TracksAsync(60, language: i => i < 30 ? "fr" : "en");
        var french = new MusicCategory { StationId = _stationId, Name = "Français" };
        await _host.WithDbAsync(async db =>
        {
            db.MusicCategories.Add(french);
            await db.SaveChangesAsync(Token);
            await db.Tracks.Where(t => t.Language == "fr")
                .ExecuteUpdateAsync(set => set.SetProperty(t => t.CategoryId, french.Id), Token);
        });
        await PublishAsync(await ClockAsync("Mixte", french.Id, _gold, _gold, _gold), Block(0, 1440));

        // Avant la génération, puis à plus de 48 h : la moyenne de l'heure type, un titre sur quatre.
        var far = DateOnly.FromDateTime(_now.UtcDateTime).AddDays(7);
        Assert.Equal(0.25, (await ForecastAsync(far))!.Value, 3);
        await GenerateAsync();
        Assert.InRange((await ForecastAsync(far.AddDays(-6)))!.Value, 0.2, 0.3);
    }

    private async Task<double?> ForecastAsync(DateOnly day) => await _host.WithScopeAsync(async s =>
        (await s.GetRequiredService<QuotaReport>().BuildAsync(_stationId, day, day, Token)).Rows[0].ForecastShare);

    private static SlotContent Block(int hour, int minutes, Guid? clock = null) =>
        new(Guid.CreateVersion7(), DayOfWeek.Wednesday, new(hour, 0), minutes, ScheduleKind.Music, null, clock);

    private static List<(DateTimeOffset, int, string?)> Picks(IEnumerable<ClockHour> hours) =>
        [.. hours.SelectMany(h => h.Picks.Select(p => (h.StartsAt, p.Position, p.MediaRef))).Order()];

    /// <summary>Titres de quatre minutes, chacun de son artiste.</summary>
    private Task TracksAsync(int count, double seconds = 240, Func<int, string>? language = null) =>
        _host.WithDbAsync(async db =>
        {
            for (var i = 0; i < count; i++)
            {
                var media = _sim.Station.Read(s => s.Library.Add($"musique/clock-{i}.mp3", seconds));
                var track = new Track
                {
                    StationId = _stationId,
                    AzuraCastId = media.Id,
                    MediaRef = media.UniqueId,
                    Path = media.Path,
                    Title = $"Titre {i}",
                    Artist = $"Artiste {i}",
                    LengthMs = (int)(seconds * 1000),
                    CategoryId = _gold,
                    Language = language?.Invoke(i),
                };
                db.Tracks.Add(track);
                db.TrackMedia.Add(new() { StationId = _stationId, TrackId = track.Id, MediaRef = media.UniqueId });
            }

            await db.SaveChangesAsync(Token);
        });

    private async Task<Guid> ClockAsync(string name = "Journée", params Guid[] categories)
    {
        var id = Guid.Empty;
        Assert.Null(await EditAsync(async e =>
        {
            (var error, id) = await e.CreateAsync(
                _stationId, name, categories.Length > 0 ? categories : [_gold], Token);
            return error;
        }));
        return id;
    }

    /// <summary>Le créneau, répété chaque jour de la semaine s'il dure la journée.</summary>
    private Task PublishAsync(Guid? clock, SlotContent slot) => _host.WithDbAsync(async db =>
    {
        var number = await db.ScheduleVersions.CountAsync(Token) + 1;
        var version = new ScheduleVersion
        {
            StationId = _stationId,
            AuthorId = _userId,
            Status = ScheduleStatus.Published,
            Number = number,
            PublishedAt = _now,
        };
        IEnumerable<DayOfWeek> days = slot.DurationMinutes == 1440 && slot.Day == DayOfWeek.Wednesday
            ? Enum.GetValues<DayOfWeek>()
            : [slot.Day];
        version.Slots.AddRange(days.Select(day => new TemplateSlot
        {
            StationId = _stationId,
            VersionId = version.Id,
            Key = Guid.CreateVersion7(),
            Day = day,
            Time = slot.Time,
            DurationMinutes = slot.DurationMinutes,
            Kind = slot.Kind,
            ClockId = clock,
        }));
        db.ScheduleVersions.Add(version);
        await db.SaveChangesAsync(Token);
    });

    private async Task<Guid> SpareAsync(ClockHour hour)
    {
        var used = hour.Picks.Select(p => p.TrackId).ToList();
        return await _host.WithScopeAsync(s => s.GetRequiredService<PortalDbContext>().Tracks
            .Where(t => !used.Contains(t.Id)).Select(t => t.Id).FirstAsync(Token));
    }

    private Task GenerateAsync() => RunAsync(ClockPlanner.Type);

    private Task RunAsync(string type) => _host.WithScopeAsync(async services =>
    {
        await services.GetRequiredKeyedService<IJobHandler>(type)
            .HandleAsync(new Job { Type = type, Payload = "{}" }, Token);
        return true;
    });

    private async Task AdvanceAsync(int seconds)
    {
        for (var done = 0; done < seconds; done += 60)
        {
            _host.Time.Now = _sim.Time.Now = _host.Time.Now.AddSeconds(60);
            await RunAsync(PlayCollector.Type);
        }

        await RunAsync(PlanSettler.Type);
    }

    private Task<string?> EditAsync(Func<ClockEditor, Task<string?>> action) =>
        _host.WithScopeAsync(s => action(s.GetRequiredService<ClockEditor>()));

    private Task<string?> PlanAsync(Func<ClockPlanner, Task<string?>> action) =>
        _host.WithScopeAsync(s => action(s.GetRequiredService<ClockPlanner>()));

    private Task<List<ClockHour>> HoursAsync(bool all = false) => _host.WithScopeAsync(s => s
        .GetRequiredService<PortalDbContext>().ClockHours.AsNoTracking().Include(h => h.Picks)
        .Where(h => all || h.EndsAt > _host.Time.Now).OrderBy(h => h.StartsAt).ToListAsync(Token));

    private Task<List<PlayoutItem>> ItemsAsync(bool all = false) => _host.WithScopeAsync(s => s
        .GetRequiredService<PortalDbContext>().PlayoutItems.AsNoTracking()
        .Where(i => all || i.Status == PlayoutStatus.Planned || i.Status == PlayoutStatus.Synced)
        .OrderBy(i => i.DueAt).ToListAsync(Token));

    private Task<List<Play>> PlaysAsync() => _host.WithScopeAsync(s => s
        .GetRequiredService<PortalDbContext>().Plays.AsNoTracking().OrderBy(p => p.StartedAt).ToListAsync(Token));
}
