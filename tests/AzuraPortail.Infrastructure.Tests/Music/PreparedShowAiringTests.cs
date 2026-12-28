using AzuraPortail.Core.Access;
using AzuraPortail.Core.Accounts;
using AzuraPortail.Core.Music;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Music;
using AzuraPortail.Infrastructure.Playout;
using AzuraPortail.Infrastructure.Plays;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests.Music;

/// <summary>
/// VT-08 : diffusion d'une émission préparée, contre le simulateur. Il est 14 h à Paris, le créneau va de 16 h à
/// 17 h. Titres de quatre minutes, voix de 30 s posée 10 s sur le premier titre et finie 8 s sous le deuxième.
/// </summary>
public sealed partial class PreparedShowTests
{
    private static readonly VoiceMix _mix = new(10_000, 8_000, -6);

    private static DateTimeOffset At(int hour, int minute) => new(2026, 6, 10, hour, minute, 0, TimeSpan.Zero);

    [Fact]
    public async Task The_show_replaces_the_auto_dj_and_every_sound_is_proven()
    {
        var id = await ShowWithVoiceAsync();
        await SendAsync();
        var item = await ItemAsync();
        Assert.Equal((PlayoutSource.Show, "Journée", At(14, 0), At(15, 0), 30),
            (item.Source, item.Label, item.DueAt, item.WindowEnd, item.Priority));
        Assert.Equal((1, _mix), item.Media.Where(m => m.AudioVersionId is not null).Select(m => (m.Position, m.Mix!)).Single());
        Assert.Equal(PreparedState.Ready, (await ViewAsync(id)).State);

        await AdvanceToAsync(At(14, 30));
        var view = await ViewAsync(id);
        Assert.Equal((PreparedState.OnAir, false), (view.State, view.Editable));
        Assert.Equal([PlayoutStatus.Aired, PlayoutStatus.Aired, PlayoutStatus.Aired], view.Items.Take(3).Select(i => i.State));
        Assert.Null(view.Items[^1].State);

        await AdvanceToAsync(At(15, 20));
        item = await ItemAsync();
        Assert.Equal(PlayoutStatus.Aired, item.Status);
        // La liste déborde exprès : les derniers titres sont annulés, pas manqués.
        Assert.Equal(PlayoutStatus.Cancelled, item.Media[^1].Status);
        Assert.DoesNotContain(item.Media, m => m.Status is PlayoutStatus.Missed or PlayoutStatus.Partial);
        Assert.Equal(PlayoutStatus.Aired, (await ViewAsync(id)).State);
        Assert.Empty(await NotifiedAsync());
    }

    [Theory]
    [InlineData(4, PlayoutStatus.Partial, PlayoutStatus.Partial)] // Pendant le premier titre, parti à 14:02:05.
    [InlineData(1, PlayoutStatus.Missed, PlayoutStatus.Missed)] // Avant le premier son.
    public async Task A_live_stops_the_show_for_good_and_warns_once(int minute, string status, string first)
    {
        var id = await ShowWithVoiceAsync();
        await SendAsync();
        await AdvanceToAsync(At(14, minute));
        _sim.Station.Write(s => s.SetLive(true, "animateur"));
        await AdvanceToAsync(At(14, 10));
        _sim.Station.Write(s => s.SetLive(false, ""));
        await AdvanceToAsync(At(14, 30));
        Assert.Equal(PreparedState.Stopped, (await ViewAsync(id)).State);

        await AdvanceToAsync(At(15, 20));
        var item = await ItemAsync();
        Assert.Equal((status, first, PlayoutStatus.Missed), (item.Status, item.Media[0].Status, item.Media[1].Status));
        await _host.WithDbAsync(async db => Assert.False(
            await db.Plays.AnyAsync(p => p.PlanItemId != null && p.StartedAt >= At(14, 10), Token)));
        Assert.Equal([("prepared.stopped", 1)], await NotifiedAsync());
    }

    [Fact]
    public async Task A_break_passes_between_two_titles_and_does_not_cut_the_show()
    {
        await ShowWithVoiceAsync();
        await SendAsync();
        await _host.WithScopeAsync(async s =>
        {
            var media = _sim.Station.Read(sim => sim.Library.Add("portail/pub.mp3", 30));
            await ((PlayoutPlan)s.GetService(typeof(PlayoutPlan))!).PublishAsync(_stationId, new(
                PlayoutSource.AdBreak, "Écran", At(14, 3), At(14, 20), PlayoutMode.Soft,
                [new(media.UniqueId, "Pub", null, TimeSpan.FromSeconds(30))]), Token);
            return true;
        });
        await SendAsync();
        await AdvanceToAsync(At(15, 30));

        var items = await _host.WithScopeAsync(_ => ItemsAsync());
        Assert.All(items, i => Assert.Equal(PlayoutStatus.Aired, i.Status));
        await _host.WithDbAsync(async db =>
        {
            var plays = await db.Plays.AsNoTracking().Where(p => p.PlanItemId != null).OrderBy(p => p.StartedAt)
                .Select(p => new { p.PlanItemId, p.MediaPosition }).ToListAsync(Token);
            var show = items.Single(i => i.Source == PlayoutSource.Show).Id;
            // Titre, voix, titre ne se séparent pas : l'écran attend la jonction suivante.
            Assert.Equal([true, true, true, false, true], plays.Take(5).Select(p => p.PlanItemId == show));
        });
    }

    [Fact]
    public async Task The_plan_follows_the_list_until_five_minutes_before()
    {
        var id = await ShowWithVoiceAsync();
        await SendAsync();
        var before = await ItemAsync();
        await SendAsync();
        Assert.Equal(before.Media.Select(m => m.Id), (await ItemAsync()).Media.Select(m => m.Id)); // Rien à refaire.

        var view = await ViewAsync(id);
        Assert.Null(await ServiceAsync(s => s.MoveTitleAsync(Admin, id, view.Revision, view.Items[5].Id, 1, false, Token)));
        await SendAsync();
        var after = await ItemAsync();
        Assert.Equal((before.Id, before.Media[6].MediaRef), (after.Id, after.Media[5].MediaRef));

        view = await ViewAsync(id);
        Move(At(13, 56));
        Assert.Equal(PreparedErrors.TooLate, await ServiceAsync(s =>
            s.MoveTitleAsync(Admin, id, view.Revision, view.Items[5].Id, 1, false, Token)));
        Assert.Equal(PreparedErrors.TooLate, await ServiceAsync(s => s.DeleteAsync(Admin, id, Token)));
        Assert.False((await ViewAsync(id)).Editable);
    }

    [Fact]
    public async Task Deleting_the_list_gives_the_block_back_to_the_auto_dj()
    {
        var id = await ShowWithVoiceAsync();
        await RunAsync(ClockPlanner.Type);
        await _host.WithDbAsync(async db => Assert.True(await db.ClockHours.AnyAsync(Token)));

        await SendAsync();
        await RunAsync(ClockPlanner.Type);
        await _host.WithDbAsync(async db => Assert.False(await db.ClockHours.AnyAsync(Token)));

        Assert.Null(await ServiceAsync(s => s.DeleteAsync(Admin, id, Token)));
        await RunAsync(ClockPlanner.Type);
        await _host.WithDbAsync(async db =>
        {
            Assert.True(await db.ClockHours.AnyAsync(Token));
            Assert.Equal(PlayoutStatus.Cancelled,
                (await db.PlayoutItems.SingleAsync(i => i.Source == PlayoutSource.Show, Token)).Status);
        });
    }

    [Fact]
    public async Task Neighbouring_hours_keep_away_from_the_prepared_titles()
    {
        await TracksAsync(60);
        await _host.WithDbAsync(db =>
        {
            db.RotationRules.Add(new() { StationId = _stationId, TitleMinutes = 180, ArtistMinutes = 0, AlbumMinutes = 0 });
            return db.SaveChangesAsync(Token);
        });
        var clock = await ClockAsync();
        await PublishAsync(clock,
            new SlotContent(Guid.CreateVersion7(), DayOfWeek.Wednesday, new(16, 0), 60, ScheduleKind.Music),
            new SlotContent(Guid.CreateVersion7(), DayOfWeek.Wednesday, new(17, 0), 60, ScheduleKind.Music));
        var slot = (await ServiceAsync(s => s.SlotsAsync(Admin, Token))).First(s => s.Start.Hour == 16 && s.Date == Today);
        await RunAsync(ClockPlanner.Type);
        var id = await CreateAsync(slot.BlockKey);
        // Le même titre dans la liste et dans l'heure d'après, déjà faite.
        var next = await PicksAsync();
        var view = await ViewAsync(id);
        Assert.Null(await ServiceAsync(s => s.ReplaceTitleAsync(
            Admin, id, view.Revision, view.Items[^3].Id, next[3], false, Token)));

        await SendAsync();
        await RunAsync(ClockPlanner.Type);
        var titles = (await ViewAsync(id)).Items.Where(i => !i.Reserve).Select(i => i.TrackId!.Value).ToHashSet();
        Assert.DoesNotContain(await PicksAsync(), titles.Contains);

        async Task<List<Guid>> PicksAsync()
        {
            List<Guid> picks = [];
            await _host.WithDbAsync(async db => picks = await db.ClockHours.AsNoTracking()
                .Where(h => h.StartsAt == At(15, 0)).SelectMany(h => h.Picks).Where(p => !p.Reserve)
                .OrderBy(p => p.Position).Select(p => p.TrackId!.Value).ToListAsync(Token));
            return picks;
        }
    }

    [Fact]
    public async Task Unusable_sounds_are_left_out_and_the_rest_goes_on_air()
    {
        var id = await ShowWithVoiceAsync();
        var view = await ViewAsync(id);
        // Le titre d'après la voix disparaît : la voix ne passe pas contre un autre titre.
        await _host.WithDbAsync(db => db.Tracks.Where(t => t.Id == view.Items[2].TrackId)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.MissingSince, _now), Token));
        await SendAsync();

        var item = await ItemAsync();
        Assert.Equal(view.Items.Count - 2, item.Media.Count);
        Assert.DoesNotContain(item.Media, m => m.AudioVersionId is not null);
        Assert.Equal((view.Items[0].Id, view.Items[3].Id), (item.Media[0].PreparedItemId, item.Media[1].PreparedItemId));

        await _host.WithDbAsync(db => db.Tracks.ExecuteUpdateAsync(set => set.SetProperty(t => t.MissingSince, _now), Token));
        await SendAsync();
        Assert.Equal("hold_empty", (await ViewAsync(id)).State);
        Assert.Equal([("prepared.held", 1)], await NotifiedAsync());
    }

    [Fact]
    public async Task A_list_whose_block_left_the_grid_is_withdrawn()
    {
        var id = await ShowWithVoiceAsync();
        await SendAsync();
        await PublishAsync(null, new SlotContent(Guid.CreateVersion7(), DayOfWeek.Wednesday, new(16, 0), 60, ScheduleKind.Live));
        await SendAsync();
        await SendAsync();

        Assert.Equal("hold_slot", (await ViewAsync(id)).State);
        Assert.Equal([("prepared.held", 1)], await NotifiedAsync());
        await AdvanceToAsync(At(14, 30));
        await _host.WithDbAsync(async db => Assert.False(await db.Plays.AnyAsync(p => p.PlanItemId != null, Token)));
    }

    [Fact]
    public async Task An_older_plugin_leaves_the_block_to_the_auto_dj_until_it_is_updated()
    {
        var id = await ShowWithVoiceAsync();
        await SendAsync();
        await SetIssueAsync("show_unavailable"); // Ce que pose l'envoi du plan sans la capacité `show`.
        await RunAsync(SendPreparedShows.Type);
        await RunAsync(ClockPlanner.Type);

        Assert.Equal("hold_plugin", (await ViewAsync(id)).State);
        Assert.Equal([("prepared.held", 1)], await NotifiedAsync());
        await _host.WithDbAsync(async db => Assert.True(await db.ClockHours.AnyAsync(Token)));

        await SetIssueAsync(null);
        await RunAsync(SendPreparedShows.Type);
        await RunAsync(ClockPlanner.Type);
        Assert.Equal(PreparedState.Ready, (await ViewAsync(id)).State);
        await _host.WithDbAsync(async db => Assert.False(await db.ClockHours.AnyAsync(Token)));

        Task SetIssueAsync(string? issue) => _host.WithDbAsync(db => db.PlayoutItems.ExecuteUpdateAsync(
            set => set.SetProperty(i => i.Issue, issue), Token));
    }

    [Fact]
    public async Task A_missing_voice_is_reported_to_the_station_manager_and_to_the_preparer()
    {
        await _host.WithDbAsync(async db =>
        {
            db.Users.Add(new()
            {
                StationId = _stationId,
                Email = "resp@example.test",
                Name = "R",
                Grants = { new() { StationId = _stationId, Role = Role.StationManager } },
            });
            db.Users.Add(new() { StationId = _stationId, Email = "autre@example.test", Name = "X" });
            await db.SaveChangesAsync(Token);
        });
        await ShowWithVoiceAsync();
        await SendAsync();
        // Effacée d'AzuraCast après l'envoi : les titres passent, pas elle.
        _sim.Station.Write(s => s.Library.Remove("portail/voix.mp3"));
        await AdvanceToAsync(At(15, 20));

        var item = await ItemAsync();
        Assert.Equal((PlayoutStatus.Partial, PlayoutStatus.Missed), (item.Status, item.Media[1].Status));
        await _host.WithDbAsync(async db =>
        {
            var sent = await db.Notifications.AsNoTracking().Join(db.Users, n => n.UserId, u => u.Id, (n, u) => new { u.Email, n.Type, n.Data })
                .OrderBy(n => n.Email).ToListAsync(Token);
            Assert.Equal(["a@example.test", "resp@example.test"], sent.Select(n => n.Email));
            Assert.All(sent, n => Assert.Equal("prepared.incomplete", n.Type));
            Assert.Contains("Voix", sent[0].Data, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task A_station_voice_track_during_the_show_is_flagged_and_does_not_shift_the_times()
    {
        var id = await ShowWithVoiceAsync();
        var before = await ViewAsync(id);
        await _host.WithDbAsync(async db =>
        {
            db.PlayoutItems.Add(new()
            {
                StationId = _stationId,
                Source = PlayoutSource.VoiceTrack,
                Label = "Météo",
                DueAt = At(14, 10),
                WindowEnd = At(14, 15),
                Mode = PlayoutMode.Soft,
                Priority = 40,
                Media = { new() { Position = 0, MediaRef = "m", Title = "Météo", DurationMs = 60_000 } },
            });
            await db.SaveChangesAsync(Token);
        });

        var view = await ViewAsync(id);
        Assert.Equal((PlayoutSource.VoiceTrack, "Météo"), view.Events.Select(e => (e.Kind, e.Label)).Single());
        Assert.Equal(before.Items.Select(i => i.At), view.Items.Select(i => i.At));
    }

    /// <summary>Créneau de 16 h à 17 h préparé, une voix après le premier titre.</summary>
    private async Task<Guid> ShowWithVoiceAsync()
    {
        await TracksAsync(60);
        await _host.WithDbAsync(db => db.Tracks.ExecuteUpdateAsync(
            set => set.SetProperty(t => t.IntroEndMs, 8_000).SetProperty(t => t.OutroStartMs, 230_000), Token));
        var id = await CreateAsync(await BlockAsync(16, 60));
        var sound = await SoundAsync(30_000);
        var media = _sim.Station.Read(s => s.Library.Add("portail/voix.mp3", 30));
        await _host.WithDbAsync(db => db.AudioVersions.Where(v => v.AssetId == sound)
            .ExecuteUpdateAsync(set => set.SetProperty(v => v.AzuracastMediaId, media.UniqueId), Token));
        var view = await ViewAsync(id);
        Assert.Null(await ServiceAsync(s => s.AddVoiceAsync(
            Admin, id, view.Revision, view.Items[0].Id, sound, _mix, Token)));
        return id;
    }

    private async Task SendAsync()
    {
        await RunAsync(SendPreparedShows.Type);
        await RunAsync(PlanPusher.Type);
        await RunAsync(SendPreparedShows.Type);
    }

    private void Move(DateTimeOffset now) => _host.Time.Now = _sim.Time.Now = now;

    private async Task AdvanceToAsync(DateTimeOffset end)
    {
        while (_host.Time.Now < end)
        {
            Move(_host.Time.Now.AddSeconds(50) < end ? _host.Time.Now.AddSeconds(50) : end);
            await RunAsync(PlayCollector.Type);
            await RunAsync(PlanSettler.Type);
            await RunAsync(PlanPusher.Type);
            await RunAsync(SendPreparedShows.Type);
        }
    }

    private async Task<List<PlayoutItem>> ItemsAsync()
    {
        List<PlayoutItem> items = [];
        await _host.WithDbAsync(async db => items = await db.PlayoutItems.AsNoTracking()
            .Include(i => i.Media.OrderBy(m => m.Position)).ToListAsync(Token));
        return items;
    }

    private async Task<PlayoutItem> ItemAsync() => Assert.Single(await ItemsAsync());

    private async Task<List<(string Type, int Count)>> NotifiedAsync()
    {
        List<(string, int)> types = [];
        await _host.WithDbAsync(async db => types = [.. (await db.Notifications.AsNoTracking().ToListAsync(Token))
            .GroupBy(n => n.Type).Select(g => (g.Key, g.Count()))]);
        return types;
    }
}
