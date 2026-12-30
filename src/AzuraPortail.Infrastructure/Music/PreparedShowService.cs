using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Music;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Core.Segments;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using AzuraPortail.Infrastructure.Schedules;
using AzuraPortail.Infrastructure.Segments;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Music;

public static class PreparedErrors
{
    public const string NotFound = "prepared_not_found";
    public const string Exists = "prepared_exists";
    public const string TooLate = "prepared_too_late";

    /// <summary>Aucun titre possible : rien à préparer.</summary>
    public const string Empty = "prepared_empty";

    /// <summary>La liste a changé depuis son affichage.</summary>
    public const string Changed = "prepared_changed";

    /// <summary>Le changement touche un titre voisin d'une voix : à confirmer.</summary>
    public const string VoiceAffected = "prepared_voice_affected";

    /// <summary>Une voix ne serait plus entre deux titres.</summary>
    public const string VoiceOrphan = "prepared_voice_orphan";

    public const string Invalid = "prepared_invalid";
    public const string SoundNotFound = "prepared_sound_not_found";
}

/// <param name="Id">Liste déjà préparée. Nul : le créneau reste à préparer.</param>
/// <param name="SlotChanged">La grille ne porte plus ce créneau tel qu'il a été préparé.</param>
public sealed record PreparedSlot(
    Guid? Id, Guid BlockKey, DateOnly Date, DateTimeOffset Start, DateTimeOffset End, string? Show, string Clock,
    bool SlotChanged, string? State = null);

/// <param name="State">Preuve du journal : <c>aired</c>, <c>partial</c>, <c>missed</c>, <c>cancelled</c>. Nul : pas encore jugé.</param>
public sealed record PreparedItemView(
    Guid Id, string Kind, DateTimeOffset At, Guid? TrackId, string? Title, string? Artist, int DurationMs,
    string? Gap, bool Reserve, bool Manual, Guid? SoundId, Guid? VersionId, VoiceMix? Mix,
    IReadOnlyList<string> Warnings, string? State);

/// <summary>État d'une liste vis-à-vis de l'antenne (VT-08).</summary>
public static class PreparedState
{
    /// <summary>Pas encore dans le plan : au-delà de 48 h, ou envoi en cours.</summary>
    public const string Waiting = "waiting";

    /// <summary>Reçue par AzuraCast.</summary>
    public const string Ready = "ready";

    public const string OnAir = "on_air";

    /// <summary>Arrêtée par un direct.</summary>
    public const string Stopped = "stopped";

    /// <summary>Station à redémarrer.</summary>
    public const string Unavailable = "unavailable";

    /// <summary>Finie, preuves en cours de lecture.</summary>
    public const string Ended = "ended";

    /// <summary>Suivi de la raison, voir <see cref="PreparedHold"/> : <c>hold_slot</c>.</summary>
    public const string HoldPrefix = "hold_";

    public static string Of(PreparedShow show, PlayoutItem? item, DateTimeOffset now) =>
        Of(show.Hold, show.AirState, show.StartsAt, item, now);

    /// <summary>Même lecture pour une émission enregistrée (PAD-04).</summary>
    public static string Of(
        string? hold, string? airState, DateTimeOffset start, PlayoutItem? item, DateTimeOffset now) => (airState, item) switch
        {
            (_, { Status: PlayoutStatus.Aired or PlayoutStatus.Partial or PlayoutStatus.Missed }) => item.Status,
            _ when hold is not null => HoldPrefix + hold,
            (PreparedAirState.Live, _) => Stopped,
            (PreparedAirState.Unavailable, _) => Unavailable,
            (PreparedAirState.Ended, _) => Ended,
            (PreparedAirState.Open, _) when now >= start => OnAir,
            (_, { Status: PlayoutStatus.Synced }) => Ready,
            _ => Waiting,
        };
}

/// <summary>
/// Écran publicitaire ou chronique prévu pendant le créneau, ou intervention H24, qui ne passera pas : l'émission a
/// ses propres voix.
/// </summary>
public sealed record PreparedEvent(string Kind, DateTimeOffset At, string Label, int DurationMs, bool Strict);

public sealed record PreparedView(
    Guid Id, DateOnly Date, DateTimeOffset Start, DateTimeOffset End, string? Show, string Clock, int Revision,
    bool Editable, bool SlotChanged, double? FrenchShare, double? FrenchHighShare,
    IReadOnlyList<PreparedItemView> Items, IReadOnlyList<PreparedEvent> Events, string State);

/// <summary>
/// Préparation d'une émission voice-trackée (VT-06, VT-07). La liste est figée et ne change que par une action ;
/// <see cref="SendPreparedShows"/> l'envoie à l'antenne (VT-08). Droits : ceux de l'émission du créneau et la bibliothèque, ou, sans
/// émission, le programmateur musical, le responsable d'antenne et l'admin.
/// </summary>
public sealed class PreparedShowService(
    PortalDbContext db, ClockPlanner planner, ScheduleService schedules, VoiceTrackService voices, PlayoutPlan plan,
    JobQueue queue, AuditLog audit,
    TimeProvider time)
{
    private const string Track = "track";
    private const string Voice = "voice";

    public static bool CanPrepare(SegmentActor actor, Guid? showId) => showId is { } show
        ? VoiceTrackService.CanSchedule(actor, show) && VoiceTrackService.CanChain(actor)
        : actor.Rights.Allows(PortalAction.MusicLibrary, AccessLevel.Write)
            || actor.Rights.Allows(PortalAction.PublishSchedule, AccessLevel.Write);

    /// <summary>Créneaux à préparer des jours à venir, et listes déjà faites.</summary>
    public async Task<IReadOnlyList<PreparedSlot>> SlotsAsync(SegmentActor actor, CancellationToken cancellationToken)
    {
        if (await db.FirstStationIdAsync(cancellationToken) is not { } stationId)
        {
            return [];
        }

        var clock = await VoiceTrackService.ClockAsync(db, stationId, time, cancellationToken);
        var now = clock.UtcNow;
        var blocks = await BlocksAsync(clock, clock.Today, cancellationToken);
        var lists = await db.PreparedShows.AsNoTracking().Where(s => s.StationId == stationId && s.EndsAt > now)
            .ToListAsync(cancellationToken);
        var clocks = await db.MusicClocks.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.StationId == stationId).Include(c => c.Slots)
            .ToDictionaryAsync(c => c.Id, cancellationToken);
        var shows = await db.Shows.IgnoreQueryFilters().AsNoTracking()
            .ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);

        var listIds = lists.ConvertAll(l => (Guid?)l.Id);
        var sent = await db.PlayoutItems.AsNoTracking()
            .Where(i => listIds.Contains(i.PreparedShowId) && i.Status != PlayoutStatus.Cancelled)
            .ToDictionaryAsync(i => i.PreparedShowId!.Value, cancellationToken);

        var prepared = lists.Where(l => CanPrepare(actor, l.ShowId)).Select(l => new PreparedSlot(
            l.Id, l.BlockKey, l.Date, clock.ToLocal(l.StartsAt), clock.ToLocal(l.EndsAt), Name(shows, l.ShowId),
            clocks[l.ClockId].Name, Changed(l, blocks), PreparedState.Of(l, sent.GetValueOrDefault(l.Id), now)));
        var free = blocks
            .Where(b => PreparedShow.CanEdit(b.StartUtc, now) && CanPrepare(actor, b.Planned.ShowId)
                && b.Planned.ClockId is { } id && clocks.TryGetValue(id, out var c)
                && c is { DeletedAt: null, Slots.Count: > 0 }
                && !lists.Exists(l => l.BlockKey == b.Planned.Key && l.Date == b.Planned.Date))
            .Select(b => new PreparedSlot(
                null, b.Planned.Key, b.Planned.Date, clock.ToLocal(b.StartUtc), clock.ToLocal(b.EndUtc),
                Name(shows, b.Planned.ShowId), clocks[b.Planned.ClockId!.Value].Name, false));
        return [.. prepared.Concat(free).OrderBy(s => s.Start)];
    }

    public async Task<SegmentResult<Guid>> CreateAsync(
        SegmentActor actor, DateOnly date, Guid blockKey, CancellationToken cancellationToken)
    {
        if (await db.FirstStationIdAsync(cancellationToken) is not { } stationId)
        {
            return Fail<Guid>(PreparedErrors.NotFound);
        }

        await using var scope = await PlayoutLock.TakeAsync(db, stationId, cancellationToken);
        var clock = await VoiceTrackService.ClockAsync(db, stationId, time, cancellationToken);
        var block = (await BlocksAsync(clock, clock.Today, cancellationToken))
            .FirstOrDefault(b => b.Planned.Date == date && b.Planned.Key == blockKey);
        if (block?.Planned.ClockId is not { } clockId || !CanPrepare(actor, block.Planned.ShowId))
        {
            return Fail<Guid>(PreparedErrors.NotFound);
        }

        if (!PreparedShow.CanPrepare(date, block.StartUtc, clock.Today, clock.UtcNow))
        {
            return Fail<Guid>(PreparedErrors.TooLate);
        }

        if (await db.PreparedShows.AnyAsync(
            s => s.StationId == stationId && s.Date == date && s.BlockKey == blockKey, cancellationToken))
        {
            return Fail<Guid>(PreparedErrors.Exists);
        }

        var music = await db.MusicClocks.AsNoTracking().Include(c => c.Slots)
            .SingleOrDefaultAsync(c => c.Id == clockId, cancellationToken);
        if (music is null || music.Slots.Count == 0)
        {
            return Fail<Guid>(PreparedErrors.Empty);
        }

        var events = await EventsAsync(stationId, block.StartUtc, block.EndUtc, cancellationToken);
        var picks = await planner.GenerateBlockAsync(
            stationId, music, block.StartUtc, block.EndUtc, Interruptions(events),
            await planner.PreparedTitlesAsync(stationId, null, cancellationToken), cancellationToken);
        if (!picks.Any(p => p.Track is not null))
        {
            return Fail<Guid>(PreparedErrors.Empty);
        }

        var show = new PreparedShow
        {
            StationId = stationId,
            BlockKey = blockKey,
            Date = date,
            StartsAt = block.StartUtc,
            EndsAt = block.EndUtc,
            ClockId = clockId,
            ShowId = block.Planned.ShowId,
            PreparedById = actor.UserId,
        };
        show.Items.AddRange(picks.Select((pick, position) => new PreparedItem
        {
            PreparedShowId = show.Id,
            Position = position,
            TrackId = pick.Track?.TrackId,
            CategoryId = pick.CategoryId,
            Gap = pick.Gap,
            Reserve = pick.Reserve,
        }));
        db.PreparedShows.Add(show);
        audit.Add(stationId, AuditActions.PreparedShowCreated, "prepared_show", show.Id, Label(date),
            after: new { show.BlockKey, show.ClockId, show.ShowId, titles = show.Items.Count });
        await RequestAsync(stationId, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return SegmentResult<Guid>.Ok(show.Id);
    }

    public async Task<PreparedView?> GetAsync(SegmentActor actor, Guid id, CancellationToken cancellationToken)
    {
        var show = await db.PreparedShows.AsNoTracking().Include(s => s.Items)
            .SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (show is null || !CanPrepare(actor, show.ShowId))
        {
            return null;
        }

        var clock = await VoiceTrackService.ClockAsync(db, show.StationId, time, cancellationToken);
        var items = Ordered(show);
        var events = await EventsAsync(show.StationId, show.StartsAt, show.EndsAt, cancellationToken);
        var trackIds = items.Select(i => i.TrackId).OfType<Guid>().ToList();
        var aired = (await db.Tracks.AsNoTracking().Where(t => trackIds.Contains(t.Id)).ToListAsync(cancellationToken))
            .ToDictionary(t => t.Id, t => t.AiredMs);
        var times = PreparedList.Times(items, show.StartsAt, aired, Interruptions(events));
        var judged = await planner.JudgeAsync(
            show.StationId, show.StartsAt, items, times,
            await planner.PreparedTitlesAsync(show.StationId, show.Id, cancellationToken), cancellationToken);
        var sounds = await SoundsAsync(items, show.StartsAt, cancellationToken);
        var sent = await db.PlayoutItems.AsNoTracking().Include(i => i.Media).SingleOrDefaultAsync(
            i => i.PreparedShowId == id && i.Status != PlayoutStatus.Cancelled, cancellationToken);
        var states = sent?.Media.Where(m => m.PreparedItemId is not null)
            .ToDictionary(m => m.PreparedItemId!.Value, m => m.Status) ?? [];
        var neighbours = PreparedList.Neighbours(items);
        var shows = await db.Shows.IgnoreQueryFilters().AsNoTracking().Where(s => s.Id == show.ShowId)
            .ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
        var music = await db.MusicClocks.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.Id == show.ClockId).Select(c => c.Name).SingleAsync(cancellationToken);
        var language = items.Where(i => !i.Reserve && i.TrackId is { } t && judged.Tracks.ContainsKey(t))
            .Aggregate(default(LanguageMix), (sum, item) =>
            {
                var track = judged.Tracks[item.TrackId!.Value];
                var category = judged.Categories.GetValueOrDefault(item.CategoryId ?? track.CategoryId ?? Guid.Empty);
                return sum + LanguageMix.Of(category?.Dressing == true ? MusicRules.Instrumental : track.Language);
            });

        return new(
            show.Id, show.Date, clock.ToLocal(show.StartsAt), clock.ToLocal(show.EndsAt), Name(shows, show.ShowId),
            music, show.Revision, PreparedShow.CanEdit(show.StartsAt, clock.UtcNow),
            Changed(show, await BlocksAsync(clock, show.Date, cancellationToken)),
            language.Share, language.HighShare,
            [.. items.Select((item, index) => View(item, clock.ToLocal(times[index])))],
            [.. events.Select(e => e with { At = clock.ToLocal(e.At) })],
            PreparedState.Of(show, sent, clock.UtcNow));

        PreparedItemView View(PreparedItem item, DateTimeOffset at)
        {
            if (item.IsVoice)
            {
                var warnings = new List<string>();
                if (sounds.TryGetValue(item.SoundId!.Value, out var problem))
                {
                    warnings.Add(problem);
                }

                var (previous, next) = neighbours[item.Id];
                if (previous is { } p && next is { } n && judged.Tracks.TryGetValue(p, out var before)
                    && judged.Tracks.ContainsKey(n))
                {
                    if (item.Mix is { } mix && mix.VoiceLeadMs > before.Cues.OutroMs(before.LengthMs))
                    {
                        warnings.Add("covers_singing");
                    }
                }
                else
                {
                    warnings.Add("orphan");
                }

                if (item.NeedsListening)
                {
                    warnings.Add("needs_listening");
                }

                return new(item.Id, Voice, at, null, item.VoiceTitle, null, item.VoiceMs ?? 0, null, false, false,
                    item.SoundId, item.SoundVersionId, item.Mix, warnings, states.GetValueOrDefault(item.Id));
            }

            var song = item.TrackId is { } id ? judged.Tracks.GetValueOrDefault(id) : null;
            var title = song is null ? null : song.Title.Length > 0 ? song.Title : song.Path;
            return new(item.Id, Track, at, item.TrackId, title, song?.Artist, song?.AiredMs ?? 0, item.Gap,
                item.Reserve, item.Manual, null, null, null,
                judged.Warnings.TryGetValue(item.Id, out var warning) ? [warning] : [],
                states.GetValueOrDefault(item.Id));
        }
    }

    public async Task<string?> DeleteAsync(SegmentActor actor, Guid id, CancellationToken cancellationToken)
    {
        var found = await db.PreparedShows.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (found is null || !CanPrepare(actor, found.ShowId))
        {
            return PreparedErrors.NotFound;
        }

        await using var scope = await PlayoutLock.TakeAsync(db, found.StationId, cancellationToken);
        var show = await db.PreparedShows.SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (show is null)
        {
            return PreparedErrors.NotFound;
        }

        var item = await db.PlayoutItems.AsNoTracking().SingleOrDefaultAsync(
            i => i.PreparedShowId == id && (i.Status == PlayoutStatus.Planned || i.Status == PlayoutStatus.Synced),
            cancellationToken);
        if (item is not null)
        {
            if (!PreparedShow.CanEdit(show.StartsAt, time.GetUtcNow()))
            {
                return PreparedErrors.TooLate;
            }

            try
            {
                await plan.CancelAsync(show.StationId, item.Id, cancellationToken);
            }
            catch (PlayoutException exception)
            {
                return exception.Code == PlayoutErrors.AlreadyStarted ? PreparedErrors.TooLate : exception.Code;
            }
        }

        db.PreparedShows.Remove(show);
        await planner.RequestAsync(show.StationId, cancellationToken);
        audit.Add(show.StationId, AuditActions.PreparedShowDeleted, "prepared_show", show.Id, Label(show.Date));
        await scope.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>Ajoute un titre après cette ligne ; nulle : en tête.</summary>
    public Task<string?> AddTitleAsync(
        SegmentActor actor, Guid id, int revision, Guid? afterId, Guid trackId, bool confirm,
        CancellationToken cancellationToken) =>
        EditAsync(actor, id, revision, confirm, new { op = "add", afterId, trackId }, async (show, items) =>
        {
            var index = After(items, afterId);
            if (index is null)
            {
                return PreparedErrors.Invalid;
            }

            var item = new PreparedItem { PreparedShowId = show.Id, Position = 0, TrackId = trackId, Manual = true };
            items.Insert(index.Value, item);
            db.PreparedItems.Add(item); // Clé déjà remplie : EF la prendrait pour une ligne existante.
            return await RefuseTrackAsync(show, items, item, trackId, cancellationToken);
        }, cancellationToken);

    public Task<string?> ReplaceTitleAsync(
        SegmentActor actor, Guid id, int revision, Guid itemId, Guid trackId, bool confirm,
        CancellationToken cancellationToken) =>
        EditAsync(actor, id, revision, confirm, new { op = "replace", itemId, trackId }, async (show, items) =>
        {
            if (items.Find(i => i.Id == itemId) is not { IsVoice: false } item)
            {
                return PreparedErrors.Invalid;
            }

            (item.TrackId, item.Gap, item.Manual, item.CategoryId) = (trackId, null, true, null);
            return await RefuseTrackAsync(show, items, item, trackId, cancellationToken);
        }, cancellationToken);

    public Task<string?> MoveTitleAsync(
        SegmentActor actor, Guid id, int revision, Guid itemId, int step, bool confirm,
        CancellationToken cancellationToken) =>
        EditAsync(actor, id, revision, confirm, new { op = "move", itemId, step }, (_, items) =>
            Task.FromResult(PreparedList.Move(items, itemId, step) ? null : PreparedErrors.Invalid), cancellationToken);

    /// <summary>Retire un titre ou une voix.</summary>
    public Task<string?> RemoveAsync(
        SegmentActor actor, Guid id, int revision, Guid itemId, bool voice, bool confirm,
        CancellationToken cancellationToken) =>
        EditAsync(actor, id, revision, confirm, new { op = "remove", itemId }, (_, items) =>
        {
            if (items.Find(i => i.Id == itemId) is not { } item || item.IsVoice != voice)
            {
                return Task.FromResult<string?>(PreparedErrors.Invalid);
            }

            items.Remove(item);
            db.PreparedItems.Remove(item);
            return Task.FromResult<string?>(null);
        }, cancellationToken);

    /// <summary>Insère une intervention après ce titre (VT-07). Sans calage : les trois sons à la suite.</summary>
    public Task<string?> AddVoiceAsync(
        SegmentActor actor, Guid id, int revision, Guid afterId, Guid soundId, VoiceMix? mix,
        CancellationToken cancellationToken) =>
        EditAsync(actor, id, revision, false, new { op = "add_voice", afterId, soundId, mix }, async (show, items) =>
        {
            if (await voices.SoundAsync(actor, soundId, cancellationToken) is not { } sound
                || sound.StationId != show.StationId)
            {
                return PreparedErrors.SoundNotFound;
            }

            if (await VoiceTrackService.IsHeldBackAsync(db, sound.Id, cancellationToken))
            {
                return VoiceTrackService.NotApproved;
            }

            if (sound.ExpiresAt <= show.StartsAt)
            {
                return VoiceTrackService.Expired;
            }

            var index = After(items, afterId);
            if (index is null || !VoiceTrackService.CanChain(actor))
            {
                return index is null ? PreparedErrors.Invalid : VoiceTrackService.SongsForbidden;
            }

            var item = new PreparedItem
            {
                PreparedShowId = show.Id,
                Position = 0,
                SoundId = sound.Id,
                SoundVersionId = sound.CurrentVersionId,
                VoiceTitle = sound.Title[..Math.Min(PlayoutRules.MaxLabelLength, sound.Title.Length)],
                VoiceMs = await db.AudioVersions.Where(v => v.Id == sound.CurrentVersionId)
                    .Select(v => v.DurationMs).SingleAsync(cancellationToken) ?? 0,
            };
            items.Insert(index.Value, item);
            db.PreparedItems.Add(item);
            if (!PreparedList.IsBetweenTitles(items, item.Id))
            {
                return PreparedErrors.VoiceOrphan;
            }

            return await SetMixAsync(items, item, mix, cancellationToken);
        }, cancellationToken);

    /// <summary>Calage réglé à l'écoute : la voix n'est plus à réécouter.</summary>
    public Task<string?> SetVoiceAsync(
        SegmentActor actor, Guid id, int revision, Guid itemId, VoiceMix? mix, CancellationToken cancellationToken) =>
        EditAsync(actor, id, revision, false, new { op = "mix", itemId, mix }, async (_, items) =>
        {
            if (items.Find(i => i.Id == itemId) is not { IsVoice: true } item)
            {
                return PreparedErrors.Invalid;
            }

            if (!PreparedList.IsBetweenTitles(items, item.Id))
            {
                return PreparedErrors.VoiceOrphan;
            }

            item.NeedsListening = false;
            return await SetMixAsync(items, item, mix, cancellationToken);
        }, cancellationToken);

    private async Task<string?> EditAsync(
        SegmentActor actor, Guid id, int revision, bool confirm, object change,
        Func<PreparedShow, List<PreparedItem>, Task<string?>> apply, CancellationToken cancellationToken)
    {
        var found = await db.PreparedShows.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (found is null || !CanPrepare(actor, found.ShowId))
        {
            return PreparedErrors.NotFound;
        }

        // Sans validation, la transaction est annulée : un refus ne laisse rien derrière lui.
        await using var scope = await PlayoutLock.TakeAsync(db, found.StationId, cancellationToken);
        var show = await db.PreparedShows.Include(s => s.Items)
            .SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (show is null)
        {
            return PreparedErrors.NotFound;
        }

        if (show.Revision != revision)
        {
            return PreparedErrors.Changed;
        }

        if (!PreparedShow.CanEdit(show.StartsAt, time.GetUtcNow()))
        {
            return PreparedErrors.TooLate;
        }

        var items = Ordered(show);
        var before = PreparedList.Neighbours(items);
        if (await apply(show, items) is { } error)
        {
            return error;
        }

        var after = PreparedList.Neighbours(items);
        var affected = after.Where(n => before.TryGetValue(n.Key, out var old) && old != n.Value)
            .Select(n => n.Key).ToList();
        if (affected.Exists(voice => !PreparedList.IsBetweenTitles(items, voice)))
        {
            return PreparedErrors.VoiceOrphan;
        }

        if (affected.Count > 0 && !confirm)
        {
            return PreparedErrors.VoiceAffected;
        }

        foreach (var voice in items.Where(i => affected.Contains(i.Id)))
        {
            voice.NeedsListening = true;
            if (voice.Mix is { } mix)
            {
                var (previous, next) = await AroundAsync(items, voice, cancellationToken);
                voice.Mix = VoiceMix.FromCues(
                    previous!.Cues, previous.LengthMs, next!.Cues, next.LengthMs, voice.VoiceMs ?? 0,
                    mix.MusicDuckDb);
            }
        }

        PreparedList.Number(items);
        show.Revision++;
        await RequestAsync(show.StationId, cancellationToken);
        audit.Add(show.StationId, AuditActions.PreparedShowUpdated, "prepared_show", show.Id, Label(show.Date),
            after: change);
        await scope.CommitAsync(cancellationToken);
        return null;
    }

    private async Task<string?> RefuseTrackAsync(
        PreparedShow show, List<PreparedItem> items, PreparedItem item, Guid trackId,
        CancellationToken cancellationToken)
    {
        var ids = items.Select(i => i.TrackId).OfType<Guid>().ToList();
        var aired = (await db.Tracks.AsNoTracking().Where(t => ids.Contains(t.Id)).ToListAsync(cancellationToken))
            .ToDictionary(t => t.Id, t => t.AiredMs);
        var events = await EventsAsync(show.StationId, show.StartsAt, show.EndsAt, cancellationToken);
        var at = PreparedList.Times(items, show.StartsAt, aired, Interruptions(events))[items.IndexOf(item)];
        return await planner.RefusalAsync(show.StationId, trackId, at, cancellationToken);
    }

    private async Task<string?> SetMixAsync(
        List<PreparedItem> items, PreparedItem voice, VoiceMix? mix, CancellationToken cancellationToken)
    {
        var (previous, next) = await AroundAsync(items, voice, cancellationToken);
        if (previous is null || next is null)
        {
            return ClockErrors.TrackUnavailable;
        }

        if (mix?.IsValidFor(
            previous.Cues.PlayedMs(previous.LengthMs), voice.VoiceMs ?? 0, next.Cues.PlayedMs(next.LengthMs))
            == false)
        {
            return VoiceTrackService.MixInvalid;
        }

        voice.Mix = mix;
        return null;
    }

    private async Task<(Core.Music.Track? Previous, Core.Music.Track? Next)> AroundAsync(
        List<PreparedItem> items, PreparedItem voice, CancellationToken cancellationToken)
    {
        var index = items.IndexOf(voice);
        var (previous, next) = (items[index - 1].TrackId, items[index + 1].TrackId);
        var tracks = await db.Tracks.AsNoTracking()
            .Where(t => (t.Id == previous || t.Id == next) && t.RetiredAt == null && t.MissingSince == null)
            .ToListAsync(cancellationToken);
        return (tracks.Find(t => t.Id == previous), tracks.Find(t => t.Id == next));
    }

    private async Task<List<PreparedEvent>> EventsAsync(
        Guid stationId, DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken)
    {
        var ads = await db.AdBreaks.AsNoTracking()
            .Where(b => b.StationId == stationId && b.Issue == null && b.DueAt >= start && b.DueAt < end)
            .ToListAsync(cancellationToken);
        var segments = await db.Segments.AsNoTracking()
            .Where(s => s.StationId == stationId && s.DueAt >= start && s.DueAt < end
                && (s.Status == SegmentStatus.Approved || s.Status == SegmentStatus.Scheduled))
            .Select(s => new
            {
                s.Title,
                s.DueAt,
                s.Mode,
                DurationMs = db.AudioAssets.Where(a => a.Id == s.AudioAssetId).Select(a => a.DurationMs)
                    .FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
        var voiceTracks = await db.PlayoutItems.AsNoTracking().Include(i => i.Media)
            .Where(i => i.StationId == stationId && i.Source == PlayoutSource.VoiceTrack
                && i.Status != PlayoutStatus.Cancelled && i.DueAt >= start && i.DueAt < end)
            .ToListAsync(cancellationToken);
        return
        [
            .. ads.Select(b => new PreparedEvent(
                    "ad", b.DueAt, b.Name, b.MaxSeconds * 1000, b.Mode == PlayoutMode.Strict))
                .Concat(segments.Select(s => new PreparedEvent(
                    "segment", s.DueAt, s.Title, s.DurationMs ?? 0, s.Mode == PlayoutMode.Strict)))
                .Concat(voiceTracks.Select(i => new PreparedEvent(
                    PlayoutSource.VoiceTrack, i.DueAt, i.Label, (int)i.Duration.TotalMilliseconds, false)))
                .OrderBy(e => e.At),
        ];
    }

    /// <summary>Sons des voix à signaler : supprimé, périmé avant l'antenne, ou chronique refusée.</summary>
    private async Task<Dictionary<Guid, string>> SoundsAsync(
        List<PreparedItem> items, DateTimeOffset startsAt, CancellationToken cancellationToken)
    {
        var problems = new Dictionary<Guid, string>();
        foreach (var id in items.Select(i => i.SoundId).OfType<Guid>().Distinct())
        {
            var sound = await db.AudioAssets.AsNoTracking()
                .SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
            if (sound is not { Status: AudioStatus.Ready })
            {
                problems[id] = "sound_missing";
            }
            else if (sound.ExpiresAt <= startsAt)
            {
                problems[id] = "sound_expired";
            }
            else if (await VoiceTrackService.IsHeldBackAsync(db, id, cancellationToken))
            {
                problems[id] = "sound_held";
            }
        }

        return problems;
    }

    /// <summary>Créneaux « musique » à heure type de la grille publiée, de cette date à la limite de préparation.</summary>
    private async Task<List<AiringBlock>> BlocksAsync(
        StationClock clock, DateOnly from, CancellationToken cancellationToken)
    {
        var version = await schedules.PublishedAsync(cancellationToken);
        if (version is null)
        {
            return [];
        }

        var last = clock.Today.AddDays(PreparedShow.MaxDaysAhead);
        return
        [
            .. ScheduleRules.Airings(version.ToContent(), clock, from, from > last ? from : last)
                .Where(b => b.Planned.Kind == ScheduleKind.Music && b.Planned.ClockId is not null
                    && b.Planned.Date >= from),
        ];
    }

    private static bool Changed(PreparedShow show, List<AiringBlock> blocks) => !blocks.Exists(b =>
        b.Planned.Key == show.BlockKey && b.Planned.Date == show.Date && b.StartUtc == show.StartsAt
        && b.EndUtc == show.EndsAt && b.Planned.ClockId == show.ClockId && b.Planned.ShowId == show.ShowId);

    private static List<PreparedItem> Ordered(PreparedShow show) => [.. show.Items.OrderBy(i => i.Position)];

    /// <summary>Rang d'insertion après cette ligne, ou nul si elle n'existe pas.</summary>
    private static int? After(List<PreparedItem> items, Guid? id) =>
        id is null ? 0 : items.FindIndex(i => i.Id == id) is var index && index >= 0 ? index + 1 : null;

    private static List<Interruption> Interruptions(IEnumerable<PreparedEvent> events) =>
        [.. events.Where(e => e.Kind != PlayoutSource.VoiceTrack).Select(e => new Interruption(e.At, TimeSpan.FromMilliseconds(e.DurationMs)))];

    /// <summary>La liste part, ou repart, sans attendre le prochain passage.</summary>
    private Task RequestAsync(Guid stationId, CancellationToken cancellationToken) => queue.EnqueueAsync(
        SendPreparedShows.Type, new { }, stationId, cancellationToken: cancellationToken);

    private static SegmentResult<T> Fail<T>(string code) => SegmentResult<T>.Fail(code);

    private static string? Name(Dictionary<Guid, string> names, Guid? id) =>
        id is { } key ? names.GetValueOrDefault(key) : null;

    private static string Label(DateOnly date) => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
}
