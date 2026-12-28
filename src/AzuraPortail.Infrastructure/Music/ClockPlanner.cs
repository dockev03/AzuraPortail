using System.Security.Cryptography;
using System.Text.Json;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Music;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Notifications;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Music;

public static class ClockErrors
{
    public const string NotFound = "not_found";
    public const string Invalid = "clock_invalid";
    public const string NameTaken = "clock_name_taken";
    public const string InUse = "clock_in_use";

    /// <summary>Trop près de l'antenne : le titre est peut-être déjà dans la file de l'AutoDJ.</summary>
    public const string TooLate = "clock_too_late";

    public const string TrackUnavailable = "clock_track_unavailable";
    public const string TrackForbidden = "clock_track_forbidden";
    public const string TrackRepeated = "clock_track_repeated";
}

/// <summary>
/// Remplit les heures des 48 h à venir d'après les heures types de la grille publiée (MUS-04). Une heure faite ne
/// change plus, sauf réglage modifié, titre disparu ou écart rompu par ce qui est réellement passé, directs compris.
/// Sans heure type, sans titre ou en panne : rien n'est envoyé et l'AutoDJ d'AzuraCast joue (ADR-57).
/// </summary>
public sealed partial class ClockPlanner(
    PortalDbContext db, AuditLog audit, JobQueue queue, TimeProvider timeProvider) : IJobHandler
{
    public const string Type = "clock.generate";

    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    /// <summary>L'AutoDJ choisit ses titres 10 à 15 min à l'avance : en deçà, plus rien ne bouge.</summary>
    public static readonly TimeSpan Settled = TimeSpan.FromMinutes(30);

    /// <summary>Un titre jamais passé dans cette période vaut un titre jamais passé.</summary>
    public static readonly TimeSpan HistoryDepth = TimeSpan.FromDays(30);

    private static readonly TimeSpan _retention = TimeSpan.FromDays(90);

    /// <summary>L'heure prévue est estimée : un écart rompu de moins que cela ne change pas le titre.</summary>
    private static readonly TimeSpan _tolerance = TimeSpan.FromMinutes(10);

    /// <summary>Reste d'heure trop court pour être rempli.</summary>
    private static readonly TimeSpan _shortest = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan _interruptionTolerance = TimeSpan.FromMinutes(1);

    private readonly HashSet<Guid> _cancelled = [];

    private sealed record Segment(DateTimeOffset Start, DateTimeOffset End, MusicClock Clock);

    private sealed class Context
    {
        public required Guid StationId { get; init; }

        public required StationClock Clock { get; init; }

        public required SeparationRules Rules { get; init; }

        public required Dictionary<Guid, ClockCategory> Categories { get; init; }

        public required Dictionary<Guid, Track> Tracks { get; init; }

        public required Dictionary<Guid, ClockCandidate> Candidates { get; init; }

        public required ILookup<Guid, ClockCandidate> ByCategory { get; init; }

        public required List<(DateTimeOffset At, TimeSpan Duration)> Interruptions { get; init; }

        /// <summary>Ce qui est réellement passé.</summary>
        public required PlayTimeline Journal { get; init; }

        /// <summary>Titres des émissions préparées, à leur heure estimée : ils ne bougeront plus.</summary>
        public PlayTimeline Frozen { get; } = new();

        /// <summary>Ce qui est passé et ce qui est prévu.</summary>
        public required PlayTimeline Timeline { get; init; }

        public DateTime ToLocal(DateTimeOffset at) => Clock.ToLocal(at).DateTime;

        public IReadOnlyList<ClockCategory?> CategoriesOf(MusicClock clock) =>
            [.. clock.Slots.OrderBy(s => s.Position)
                .Select(s => s.CategoryId is { } id ? Categories.GetValueOrDefault(id) : null)];
    }

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        if (await db.FirstStationIdAsync(cancellationToken) is not { } stationId)
        {
            return;
        }

        var limit = timeProvider.GetUtcNow() - _retention;
        await db.ClockHours.Where(h => h.StationId == stationId && h.EndsAt < limit)
            .ExecuteDeleteAsync(cancellationToken);
        await db.PreparedShows.Where(s => s.StationId == stationId && s.EndsAt < limit)
            .ExecuteDeleteAsync(cancellationToken);
        await RunAsync(stationId, null, cancellationToken);
    }

    /// <summary>Demande une génération sans attendre le prochain passage. À appeler après un changement.</summary>
    public Task RequestAsync(Guid stationId, CancellationToken cancellationToken) => queue.EnqueueAsync(
        Type,
        new { },
        stationId,
        dedupKey: FormattableString.Invariant($"{Type}:now:{timeProvider.GetUtcNow().ToUnixTimeMilliseconds()}"),
        cancellationToken: cancellationToken);

    /// <summary>Refait une heure entière. Les titres choisis à la main restent.</summary>
    public async Task<string?> RegenerateAsync(Guid stationId, Guid hourId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await using var scope = await PlayoutLock.TakeAsync(db, stationId, cancellationToken);
        var startsAt = await db.ClockHours.Where(h => h.Id == hourId).Select(h => (DateTimeOffset?)h.StartsAt)
            .SingleOrDefaultAsync(cancellationToken);
        if (startsAt is null)
        {
            return ClockErrors.NotFound;
        }

        if (startsAt < timeProvider.GetUtcNow() + Settled)
        {
            return ClockErrors.TooLate;
        }

        audit.Add(stationId, AuditActions.ClockHourRegenerated, "clock_hour", hourId, await db.LocalDateAsync(timeProvider, startsAt.Value, cancellationToken));
        await RunAsync(stationId, hourId, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>
    /// Choisit un titre à la main. Lui seul est figé ; les titres prévus dont il rompt l'écart sont refaits, les
    /// autres restent en place.
    /// </summary>
    public async Task<string?> PinAsync(
        Guid stationId, Guid pickId, Guid trackId, CancellationToken cancellationToken)
    {
        await using var scope = await PlayoutLock.TakeAsync(db, stationId, cancellationToken);
        var (hour, pick, error) = await FindAsync(pickId, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        var context = await LoadAsync(stationId, [], cancellationToken);
        await FreezeAsync(context, cancellationToken);
        var clock = await db.MusicClocks.Include(c => c.Slots)
            .SingleOrDefaultAsync(c => c.Id == hour!.ClockId, cancellationToken);
        if (!context.Candidates.TryGetValue(trackId, out var track) || clock is null)
        {
            return ClockErrors.TrackUnavailable;
        }

        if (HourGenerator.IsForbidden(track, context.ToLocal(pick!.EstimatedAt)))
        {
            return ClockErrors.TrackForbidden;
        }

        var picks = hour!.Picks;
        if (new[] { pick.Position - 1, pick.Position + 1 }.Any(position =>
            picks.Find(p => p.Position == position)?.TrackId is { } id
            && context.Candidates.TryGetValue(id, out var neighbour)
            && neighbour.Keys.Title == track.Keys.Title))
        {
            return ClockErrors.TrackRepeated;
        }

        var before = pick.TrackId is { } old ? context.Tracks.GetValueOrDefault(old) : null;
        var now = timeProvider.GetUtcNow();
        var hours = await db.ClockHours.Include(h => h.Picks)
            .Where(h => h.StationId == stationId && h.EndsAt > now)
            .OrderBy(h => h.StartsAt)
            .ToListAsync(cancellationToken);
        Plan(context, hours);
        var pinned = new PlayTimeline();
        pinned.Add(track.Keys, pick.EstimatedAt);
        var clocks = await db.MusicClocks.AsNoTracking().Include(c => c.Slots)
            .ToDictionaryAsync(c => c.Id, cancellationToken);
        var broken = hours.Where(h => h != hour && h.StartsAt >= now + Settled && clocks.ContainsKey(h.ClockId))
            .SelectMany(h => h.Picks.Where(p => !p.Pinned && IsBroken(context, p, pinned)).Select(p => (Hour: h, Pick: p)))
            .ToLookup(p => p.Hour, p => p.Pick);
        foreach (var other in broken.SelectMany(b => b))
        {
            context.Timeline.Remove(KeysOf(context.Tracks[other.TrackId!.Value]), other.EstimatedAt);
        }

        var known = Kept(context, picks.Where(p => p.Pinned || !IsBroken(context, p, pinned)));
        known[pick.Position] = new(track, true, pick.EstimatedAt);
        Fill(context, hour, clock, known);
        foreach (var other in broken)
        {
            Fill(context, other.Key, clocks[other.Key.ClockId], Kept(context, other.Key.Picks.Except(other)));
        }

        audit.Add(
            stationId, AuditActions.ClockPickPinned, "clock_pick", pick.Id, await db.LocalDateAsync(timeProvider, pick.EstimatedAt, cancellationToken),
            before is null ? null : new { before.Artist, before.Title },
            new { context.Tracks[trackId].Artist, context.Tracks[trackId].Title });
        await CancelAsync(cancellationToken);
        await scope.CommitChangedAsync(queue, cancellationToken);
        return null;
    }

    /// <summary>Rend le titre à la génération : il reste, mais peut changer.</summary>
    public async Task<string?> ReleaseAsync(Guid stationId, Guid pickId, CancellationToken cancellationToken)
    {
        await using var scope = await PlayoutLock.TakeAsync(db, stationId, cancellationToken);
        var (_, pick, error) = await FindAsync(pickId, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        pick!.Pinned = false;
        audit.Add(stationId, AuditActions.ClockPickReleased, "clock_pick", pick.Id, await db.LocalDateAsync(timeProvider, pick.EstimatedAt, cancellationToken));
        await scope.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>Essai de la prochaine heure, sans rien enregistrer. Nul : heure type inconnue ou vide.</summary>
    public async Task<(IReadOnlyList<HourPick> Picks, IReadOnlyDictionary<Guid, Track> Tracks)?> PreviewAsync(
        Guid stationId, Guid clockId, CancellationToken cancellationToken)
    {
        var clock = await db.MusicClocks.AsNoTracking().Include(c => c.Slots)
            .SingleOrDefaultAsync(c => c.Id == clockId, cancellationToken);
        if (clock is null || clock.Slots.Count == 0)
        {
            return null;
        }

        var context = await LoadAsync(stationId, [], cancellationToken);
        await FreezeAsync(context, cancellationToken);
        var now = context.Clock.UtcNow;
        var start = HourGenerator.Hours(now, now.AddHours(2), context.ToLocal).First().End;

        // L'heure essayée remplace ce qui est prévu : seul ce qui la précède compte.
        Plan(context, await db.ClockHours.AsNoTracking().Include(h => h.Picks)
            .Where(h => h.StationId == stationId && h.EndsAt > now && h.StartsAt < start)
            .ToListAsync(cancellationToken));
        return (
            HourGenerator.Generate(
                new(start, start.AddHours(1), context.CategoriesOf(clock), [], new Dictionary<int, FixedPick>()),
                context.ByCategory, context.Timeline, context.Rules, context.ToLocal, Seeded(start)),
            context.Tracks);
    }

    private async Task RunAsync(Guid stationId, Guid? regenerated, CancellationToken cancellationToken)
    {
        await using var scope = await PlayoutLock.TakeAsync(db, stationId, cancellationToken);
        var now = timeProvider.GetUtcNow();
        var hours = await db.ClockHours.Include(h => h.Picks)
            .Where(h => h.StationId == stationId && h.EndsAt > now)
            .OrderBy(h => h.StartsAt)
            .ToListAsync(cancellationToken);
        var segments = await SegmentsAsync(stationId, now, cancellationToken);
        if (hours.Count == 0 && segments.Count == 0)
        {
            await scope.CommitAsync(cancellationToken);
            return;
        }

        var matched = new Dictionary<Segment, ClockHour>();
        foreach (var segment in segments)
        {
            // L'heure en cours a pu être faite en route : seule sa fin est alors la même.
            if (hours.Find(h => h.EndsAt == segment.End && h.StartsAt >= segment.Start
                && (h.StartsAt == segment.Start || segment.Start < now)
                && (h.ClockId == segment.Clock.Id || h.StartsAt >= now + Settled)) is { } hour)
            {
                matched.Add(segment, hour);
            }
        }

        var changed = false;
        foreach (var hour in hours.Except(matched.Values).ToList())
        {
            changed |= Drop(hour);
            hours.Remove(hour);
        }

        await db.SaveChangesAsync(cancellationToken); // Une heure au même début peut arriver ensuite.

        var context = await LoadAsync(stationId, hours, cancellationToken);
        await FreezeAsync(context, cancellationToken);
        foreach (var segment in segments)
        {
            var hour = matched.GetValueOrDefault(segment);
            var fingerprint = Fingerprint(context, segment.Clock);
            if (hour is null)
            {
                var start = segment.Start > now ? segment.Start : WholeSecond(now);
                if (segment.End - start < _shortest)
                {
                    continue;
                }

                hour = new()
                {
                    StationId = stationId,
                    StartsAt = start,
                    EndsAt = segment.End,
                    ClockId = segment.Clock.Id,
                    Fingerprint = fingerprint,
                };
                db.ClockHours.Add(hour);
                changed |= Fill(context, hour, segment.Clock, []);
                continue;
            }

            if (hour.StartsAt < now + Settled)
            {
                continue;
            }

            Dictionary<int, FixedPick> known;
            if (hour.Fingerprint != fingerprint || hour.ClockId != segment.Clock.Id || hour.Id == regenerated)
            {
                known = Kept(context, hour.Picks.Where(p => p.Pinned));
            }
            else
            {
                known = Kept(context, hour.Picks.Where(p => p.Pinned
                    || !(IsBroken(context, p, context.Journal) || IsBroken(context, p, context.Frozen))));
                var seconds = Interruptions(context, hour).Sum(i => i.Duration.TotalSeconds);
                if (known.Count == hour.Picks.Count(p => p.MediaRef is not null)
                    && !hour.Picks.Exists(p => p.Gap is ClockGap.NoTrack or ClockGap.Forbidden)
                    && Math.Abs(seconds - hour.InterruptionSeconds) < _interruptionTolerance.TotalSeconds)
                {
                    continue;
                }
            }

            hour.ClockId = segment.Clock.Id;
            hour.Fingerprint = fingerprint;
            changed |= Fill(context, hour, segment.Clock, known);
        }

        if (changed)
        {
            await CancelAsync(cancellationToken);
            await scope.CommitChangedAsync(queue, cancellationToken);
        }
        else
        {
            await scope.CommitAsync(cancellationToken);
        }
    }

    /// <summary>Heures à remplir : créneaux « musique » de la grille publiée qui portent une heure type.</summary>
    private async Task<List<Segment>> SegmentsAsync(
        Guid stationId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var station = await db.Stations.AsNoTracking().SingleAsync(s => s.Id == stationId, cancellationToken);
        var version = await db.ScheduleVersions.AsNoTracking()
            .Include(v => v.Slots).Include(v => v.Exceptions).AsSplitQuery()
            .Where(v => v.StationId == stationId && v.Status == ScheduleStatus.Published)
            .OrderByDescending(v => v.Number)
            .FirstOrDefaultAsync(cancellationToken);
        if (version is null || StationClock.TryCreate(station.TimeZone, timeProvider) is not { } clock)
        {
            return [];
        }

        var clocks = await db.MusicClocks.AsNoTracking().Include(c => c.Slots)
            .Where(c => c.StationId == stationId && c.Slots.Any())
            .ToDictionaryAsync(c => c.Id, cancellationToken);
        var until = now + PlayoutPlan.Horizon;

        // Une émission préparée remplace les heures types de son créneau (VT-08), si AzuraCast sait la lire.
        var prepared = await db.PreparedShows.AsNoTracking()
            .Where(s => s.StationId == stationId && s.EndsAt > now && db.PlayoutItems.Any(i =>
                i.PreparedShowId == s.Id && i.Status != PlayoutStatus.Cancelled && i.Issue == null))
            .ToListAsync(cancellationToken);
        return
        [
            .. ScheduleRules.Airings(version.ToContent(), clock, clock.DateOf(now), clock.DateOf(until))
                .Where(b => b.Planned.ClockId is { } id && clocks.ContainsKey(id) && !prepared.Exists(s => s.IsIn(b)))
                .SelectMany(b => HourGenerator.Hours(b.StartUtc, b.EndUtc, at => clock.ToLocal(at).DateTime)
                    .Select(h => new Segment(h.Start, h.End, clocks[b.Planned.ClockId!.Value])))
                .Where(s => s.End > now && s.Start < until),
        ];
    }

    private async Task<Context> LoadAsync(
        Guid stationId, IReadOnlyList<ClockHour> planned, CancellationToken cancellationToken)
    {
        var timeZone = await db.Stations.Where(s => s.Id == stationId).Select(s => s.TimeZone)
            .SingleAsync(cancellationToken);
        var clock = StationClock.TryCreate(timeZone, timeProvider)
            ?? throw new InvalidOperationException("Fuseau de la station inconnu.");
        var now = clock.UtcNow;
        var tracks = await db.Tracks.AsNoTracking().Where(t => t.StationId == stationId)
            .ToListAsync(cancellationToken);
        var windows = (await db.TrackForbiddenWindows.AsNoTracking().Where(w => w.StationId == stationId)
            .ToListAsync(cancellationToken)).ToLookup(w => w.TrackId, w => w.Window);
        var candidates = tracks
            .Where(t => t is { RetiredAt: null, MissingSince: null, AiredMs: > 0 })
            .Select(t => new ClockCandidate(
                t.Id, t.MediaRef, t.CategoryId ?? Guid.Empty, KeysOf(t), TimeSpan.FromMilliseconds(t.AiredMs),
                [.. windows[t.Id]]))
            .ToList();
        var until = now + PlayoutPlan.Horizon + TimeSpan.FromHours(1);
        var interruptions = await db.PlayoutItems.AsNoTracking().Include(i => i.Media)
            .Where(i => i.StationId == stationId && i.Source != PlayoutSource.Clock
                && i.Source != PlayoutSource.Show
                && i.Status != PlayoutStatus.Cancelled && i.Status != PlayoutStatus.Missed
                && i.DueAt > now.AddHours(-2) && i.DueAt < until)
            .ToListAsync(cancellationToken);

        var (journal, timeline) = (new PlayTimeline(), new PlayTimeline());
        foreach (var heard in await PlayHistory.LoadAsync(
            db, stationId, now - HistoryDepth, now.AddMinutes(5), tracks, cancellationToken))
        {
            // Un titre du direct absent de la bibliothèque sépare quand même son artiste.
            var keys = heard.Track is { } track ? KeysOf(track)
                : heard.Kind == HeardKind.Unidentified && heard.Play is { Artist: { } artist, Title: { } title }
                    ? TrackKeys.Of(artist, title, null, string.Empty)
                    : null;
            if (keys is not null)
            {
                journal.Add(keys, heard.Play.StartedAt);
                timeline.Add(keys, heard.Play.StartedAt);
            }
        }

        var context = new Context
        {
            StationId = stationId,
            Clock = clock,
            Rules = (await db.RotationRules.AsNoTracking()
                .SingleOrDefaultAsync(r => r.StationId == stationId, cancellationToken)
                ?? new RotationRule { StationId = stationId }).ToRules(),
            Categories = await db.MusicCategories.AsNoTracking().Where(c => c.StationId == stationId)
                .ToDictionaryAsync(
                    c => c.Id,
                    c => new ClockCategory(
                        c.Id, c.ExcludedFromQuota,
                        c.TitleRestMinutes == null ? null : TimeSpan.FromMinutes(c.TitleRestMinutes.Value)),
                    cancellationToken),
            Tracks = tracks.ToDictionary(t => t.Id),
            Candidates = candidates.ToDictionary(c => c.TrackId),
            ByCategory = candidates.ToLookup(c => c.CategoryId),
            Interruptions = [.. interruptions.Select(i => (i.DueAt, i.Duration))],
            Journal = journal,
            Timeline = timeline,
        };
        Plan(context, planned);
        return context;
    }

    /// <summary>Les écarts tiennent compte des émissions préparées, avant comme après elles.</summary>
    private async Task FreezeAsync(Context context, CancellationToken cancellationToken)
    {
        foreach (var (trackId, at) in await PreparedTitlesAsync(context.StationId, null, cancellationToken))
        {
            if (context.Tracks.TryGetValue(trackId, out var track))
            {
                context.Frozen.Add(KeysOf(track), at);
                context.Timeline.Add(KeysOf(track), at);
            }
        }
    }

    /// <summary>Ajoute à la ligne du temps les titres prévus, sauf ceux que le journal a déjà pu dire.</summary>
    private static void Plan(Context context, IEnumerable<ClockHour> hours)
    {
        var recent = context.Clock.UtcNow.AddMinutes(-15);
        foreach (var pick in hours.SelectMany(h => h.Picks).Where(p => p.EstimatedAt >= recent))
        {
            if (pick.TrackId is { } id && context.Tracks.TryGetValue(id, out var track))
            {
                context.Timeline.Add(KeysOf(track), pick.EstimatedAt);
            }
        }
    }

    /// <summary>Titres encore possibles parmi ceux-ci.</summary>
    private static Dictionary<int, FixedPick> Kept(Context context, IEnumerable<ClockPick> picks) => picks
        .Where(p => p.TrackId is { } id && context.Candidates.TryGetValue(id, out var track)
            && track.MediaRef == p.MediaRef && (p.Pinned || track.CategoryId == p.CategoryId)
            && !HourGenerator.IsForbidden(track, context.ToLocal(p.EstimatedAt)))
        .ToDictionary(p => p.Position, p => new FixedPick(
            context.Candidates[p.TrackId!.Value], p.Pinned, p.EstimatedAt));

    /// <summary>
    /// Écart tenu à la génération, rompu depuis par ces passages : un direct a joué le titre, ou il vient d'être
    /// imposé ailleurs.
    /// </summary>
    private static bool IsBroken(Context context, ClockPick pick, PlayTimeline plays) =>
        pick.Relaxed == Relaxation.None
        && pick.TrackId is { } id && context.Candidates.TryGetValue(id, out var track)
        && plays.Broken(
            track.Keys,
            context.Categories.GetValueOrDefault(pick.CategoryId ?? Guid.Empty) ?? new ClockCategory(track.CategoryId),
            context.Rules, pick.EstimatedAt, _tolerance) != Relaxation.None;

    /// <summary>Remplit l'heure et met le plan à jour. Un titre inchangé garde son élément du plan.</summary>
    private bool Fill(Context context, ClockHour hour, MusicClock clock, Dictionary<int, FixedPick> known)
    {
        foreach (var pick in hour.Picks)
        {
            if (pick.TrackId is { } id && context.Tracks.TryGetValue(id, out var track))
            {
                context.Timeline.Remove(KeysOf(track), pick.EstimatedAt);
            }
        }

        var interruptions = Interruptions(context, hour);
        hour.InterruptionSeconds = (int)interruptions.Sum(i => i.Duration.TotalSeconds);
        var picks = HourGenerator.Generate(
            new(hour.StartsAt, hour.EndsAt, context.CategoriesOf(clock), interruptions, known),
            context.ByCategory, context.Timeline, context.Rules, context.ToLocal, Seeded(hour.StartsAt));

        var changed = false;
        var rows = hour.Picks.ToDictionary(p => p.Position);
        foreach (var pick in picks)
        {
            if (!rows.Remove(pick.Position, out var row))
            {
                row = new() { HourId = hour.Id, Position = pick.Position };
                hour.Picks.Add(row);
                db.ClockPicks.Add(row); // Clé déjà remplie : EF la prendrait pour une ligne existante.
            }

            if (row.MediaRef != pick.Track?.MediaRef)
            {
                changed = true;
                Cancel(row);
                row.PinLost = row.Pinned && !pick.Pinned;
                row.PlayoutItemId = pick.Track is { } track && Publish(context, hour, pick, track) is { } item
                    ? item.Id
                    : null;
            }

            row.CategoryId = pick.CategoryId;
            row.TrackId = pick.Track?.TrackId;
            row.MediaRef = pick.Track?.MediaRef;
            row.EstimatedAt = pick.At;
            row.Reserve = pick.Reserve;
            row.Relaxed = pick.Relaxed;
            row.Gap = pick.Gap;
            row.LastPlayedAt = pick.LastPlayedAt;
            (row.Candidates, row.Eligible, row.Pinned) = (pick.Candidates, pick.Eligible, pick.Pinned);
            row.PinLost &= !pick.Pinned;
        }

        foreach (var row in rows.Values)
        {
            changed = true;
            Cancel(row);
            hour.Picks.Remove(row);
            db.ClockPicks.Remove(row);
        }

        return changed;
    }

    /// <summary>
    /// Un élément par titre, tous dus dès le début de l'heure, à une seconde d'écart : ils s'enchaînent, et un écran
    /// plus prioritaire passe entre deux titres. À la fin de l'heure, ceux qui restent expirent (ADR-57).
    /// </summary>
    private PlayoutItem Publish(Context context, ClockHour hour, HourPick pick, ClockCandidate track)
    {
        var source = context.Tracks[track.TrackId];
        var title = source.Title.Length > 0 ? source.Title : source.Path;
        var item = PlayoutPlan.NewItem(context.StationId, new(
            PlayoutSource.Clock,
            source.Artist.Length > 0 ? $"{source.Artist} - {title}" : title,
            hour.StartsAt.AddSeconds(pick.Position),
            hour.EndsAt.AddSeconds(-1),
            PlayoutMode.Soft,
            [new(track.MediaRef, title, source.Artist.Length > 0 ? source.Artist : null, track.Duration)]));
        db.PlayoutItems.Add(item);
        return item;
    }

    private void Cancel(ClockPick pick)
    {
        if (pick.PlayoutItemId is { } id)
        {
            _cancelled.Add(id);
        }
    }

    private static List<Interruption> Interruptions(Context context, ClockHour hour) =>
    [
        .. context.Interruptions.Where(i => i.At >= hour.StartsAt && i.At < hour.EndsAt)
            .Select(i => new Interruption(i.At, i.Duration)),
    ];

    /// <summary>Oublie une heure. Ses titres déjà passés, ou déjà dans la file, gardent leur preuve.</summary>
    private bool Drop(ClockHour hour)
    {
        foreach (var pick in hour.Picks)
        {
            Cancel(pick);
        }

        db.ClockHours.Remove(hour);
        return hour.Picks.Exists(p => p.PlayoutItemId is not null);
    }

    /// <summary>
    /// Annule les éléments remplacés. Le plugin garde de lui-même un titre déjà commencé.
    /// </summary>
    private async Task CancelAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        await db.PlayoutItems
            .Where(i => _cancelled.Contains(i.Id)
                && (i.Status == PlayoutStatus.Planned || i.Status == PlayoutStatus.Synced))
            .ExecuteUpdateAsync(
                set => set.SetProperty(i => i.Status, PlayoutStatus.Cancelled).SetProperty(i => i.SettledAt, now),
                cancellationToken);
        _cancelled.Clear();
    }

    private async Task<(ClockHour? Hour, ClockPick? Pick, string? Error)> FindAsync(
        Guid pickId, CancellationToken cancellationToken)
    {
        var hour = await db.ClockHours.Include(h => h.Picks)
            .SingleOrDefaultAsync(h => h.Picks.Any(p => p.Id == pickId), cancellationToken);
        return hour is null ? (null, null, ClockErrors.NotFound)
            : hour.StartsAt < timeProvider.GetUtcNow() + Settled ? (null, null, ClockErrors.TooLate)
            : (hour, hour.Picks.Single(p => p.Id == pickId), null);
    }

    /// <summary>Change dès qu'un réglage utilisé par l'heure type change.</summary>
    private static string Fingerprint(Context context, MusicClock clock) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { context.Rules, Categories = context.CategoriesOf(clock) })));

    private static TrackKeys KeysOf(Track track) => TrackKeys.Of(track.Artist, track.Title, track.Album, track.MediaRef);

    /// <summary>Même heure, même hasard : deux générations donnent les mêmes titres.</summary>
#pragma warning disable CA5394 // Choix musical, sans enjeu de sécurité.
    private static Random Seeded(DateTimeOffset start) => new((int)(start.ToUnixTimeSeconds() / 60));
#pragma warning restore CA5394

    private static DateTimeOffset WholeSecond(DateTimeOffset instant) =>
        new(instant.UtcTicks - (instant.UtcTicks % TimeSpan.TicksPerSecond), TimeSpan.Zero);
}
