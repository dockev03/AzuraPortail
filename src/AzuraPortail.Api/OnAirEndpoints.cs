using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Music;
using AzuraPortail.Core.OnAir;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Supervision;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.OnAir;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using AzuraPortail.Infrastructure.Plays;
using AzuraPortail.Infrastructure.Schedules;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Api;

/// <summary>
/// Vue « à l'antenne » (GRI-03). Chaque donnée lue ailleurs porte son âge en secondes, calculé par le serveur :
/// l'horloge du navigateur ne décide jamais qu'elle est actuelle.
/// </summary>
public static class OnAirEndpoints
{
    /// <summary>Au-delà, les éléments du plan ne sont pas listés.</summary>
    private static readonly TimeSpan _horizon = TimeSpan.FromHours(24);

    private const int MaxMarkers = 50;

    public sealed record TrackView(string? Title, string? Artist, int Listeners, int AgeSeconds);

    /// <summary>Ce que prévoit la grille publiée, pas une preuve.</summary>
    public sealed record ProgrammeView(string? Show, string Kind, DateTimeOffset Start, DateTimeOffset End);

    /// <summary><paramref name="At"/> : heure de la station.</summary>
    public sealed record UpcomingView(
        string Source, DateTimeOffset At, string? Title, string? Artist, string? Kind, string? Show);

    public sealed record ServiceView(bool Ok, int? AgeSeconds, string? Version);

    public sealed record DeviceView(string Name, string Kind, int? AgeSeconds);

    /// <param name="AgeSeconds">Depuis quand le composant est dans cet état.</param>
    /// <param name="Value">Occupation du disque, en pourcentage.</param>
    public sealed record ComponentView(
        string Component, string Status, string? Reason, int? Value, int AgeSeconds, bool Alerted);

    public sealed record EncoderView(
        string Name,
        int AgeSeconds,
        bool Online,
        bool Streaming,
        bool Silence,
        bool Clipping,
        double? Lufs,
        bool Recording,
        bool Standby,
        string Version);

    public sealed record DeskView(bool MicOpen, string? Title, string? Artist);

    /// <summary>Âges en secondes, nuls quand rien n'a jamais été reçu ou envoyé.</summary>
    public sealed record SupervisionView(
        ServiceView AzuraCast,
        ServiceView Plugin,
        int? CollectionAgeSeconds,
        int? GapAgeSeconds,
        int? PlanSentAgeSeconds,
        bool PlanPending,
        IReadOnlyList<DeviceView> Devices,
        int? CheckAgeSeconds,
        IReadOnlyList<ComponentView> Components,
        IReadOnlyList<EncoderView> Encoders,
        DeskView? Desk);

    public sealed record MarkerView(DateTimeOffset At, string? Label, string Device);

    /// <summary>Changements de dernière minute et marqueurs des dernières 24 h (STU-05, STU-06).</summary>
    public sealed record StudioView(
        IReadOnlyList<SegmentEndpoints.AlertView> Alerts, IReadOnlyList<MarkerView> Markers);

    /// <param name="Track">Nul tant qu'AzuraCast n'a jamais répondu, ou hors antenne.</param>
    /// <param name="IsLive">Nul : aucune information de moins de 60 s.</param>
    /// <param name="QueueAgeSeconds">Nul : la file n'a jamais été lue.</param>
    public sealed record OnAirView(
        TrackView? Track,
        bool? IsLive,
        ProgrammeView? Programme,
        IReadOnlyList<UpcomingView> Upcoming,
        int? QueueAgeSeconds,
        SupervisionView? Supervision,
        StudioView? Studio);

    public static void MapOnAir(this IEndpointRouteBuilder routes) =>
        routes.MapGet("/api/on-air", BuildAsync).RequireActiveAccount();

    private static async Task<OnAirView> BuildAsync(
        HttpContext context,
        PortalDbContext db,
        ScheduleService schedules,
        OnAirCache cache,
        IAzuraCastClient azuraCast,
        IAzuraCastPluginClient plugin,
        StudioAlerts alerts,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        // Lectures distantes en parallèle : une source muette ne coûte qu'une fois son délai.
        var playingRead = cache.NowPlaying.GetAsync(azuraCast.GetNowPlayingAsync, cancellationToken);
        var queueRead = cache.Queue.GetAsync(plugin.GetQueueAsync, cancellationToken);
        var rights = context.Features.GetRequiredFeature<SignedInUser>().Rights;
        var supervises = rights.Allows(PortalAction.PublishSchedule, AccessLevel.Write);
        var healthRead = supervises
            ? cache.Plugin.GetAsync(plugin.GetHealthAsync, cancellationToken)
            : null;
        var playing = await playingRead;
        var queue = await queueRead;

        var clock = await SegmentEndpoints.ClockAsync(db, time, cancellationToken);
        var now = time.GetUtcNow();
        int? Age(DateTimeOffset? instant) =>
            instant is { } at ? (int)Math.Max(0, (now - at).TotalSeconds) : null;

        var signal = LiveSignal.Pick(
            await db.LiveSignals.AsNoTracking().Where(s => s.Source == LiveSource.Studio)
                .ToListAsync(cancellationToken),
            now);
        var azuraCastFresh = playing.ReadAt is { } readAt && !OnAirRules.IsStale(readAt, now);
        var isLive = signal?.Live ?? (azuraCastFresh ? playing.Value!.Live.IsLive : null);

        TrackView? track = null;
        if (playing.Value is { IsOnline: true, NowPlayingTrack: { } current })
        {
            var asOf = OnAirRules.TrackAsOf(
                playing.ReadAt!.Value, DateTimeOffset.FromUnixTimeSeconds(current.PlayedAt), current.Duration,
                playing.Value.Live.IsLive);
            track = new(
                current.Song.Title ?? current.Song.Text, current.Song.Artist, playing.Value.Listeners.Current,
                Age(asOf)!.Value);
        }

        var names = await db.Shows.IgnoreQueryFilters().AsNoTracking()
            .ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
        var published = await schedules.PublishedAsync(cancellationToken);
        var block = published is null ? null : OnAirRules.ProgrammeAt(published.ToContent(), clock, now);
        var programme = block is null
            ? null
            : new ProgrammeView(
                block.Planned.ShowId is { } show ? names.GetValueOrDefault(show) : null, block.Planned.Kind,
                clock.ToLocal(block.StartUtc), clock.ToLocal(block.EndUtc));

        // En direct, la file de l'AutoDJ ne passera pas à l'heure annoncée : elle n'est pas montrée.
        // Pendant une émission préparée non plus : la suite est dans sa liste.
        var prepared = isLive == true ? null : await PreparedAsync(db, names, playing, supervises, now, cancellationToken);
        IReadOnlyList<PluginQueueItem> items = isLive == true || prepared is not null ? [] : queue.Value?.Items ?? [];
        var hidden = supervises ? [] : await UntitledAsync(db, items, cancellationToken);
        var queued = items.Select(i => i.PlanItemId is { } id && hidden.Contains(id)
            ? new Upcoming(UpcomingSource.Queue, i.ExpectedAt, null, null, null, null, id)
            : new Upcoming(UpcomingSource.Queue, i.ExpectedAt, i.Title, i.Artist, null, null, i.PlanItemId));
        var upcoming = OnAirRules.Merge(prepared ?? queued, await PlannedAsync(db, names, now, cancellationToken));

        return new(
            track,
            isLive,
            programme,
            [.. upcoming.Select(u => new UpcomingView(
                u.Source, clock.ToLocal(u.At), u.Title, u.Artist, u.Kind, u.Show))],
            Age(queue.ReadAt),
            healthRead is null
                ? null
                : await SupervisionAsync(db, playing, await healthRead, signal, now, Age, cancellationToken),
            supervises ? await StudioAsync(db, alerts, clock, now, cancellationToken) : null);
    }

    /// <summary>
    /// Sons suivants de l'émission préparée à l'antenne (VT-08), à leur heure estimée. Nul : aucune en cours. Une
    /// voix pas encore passée n'a de titre que pour qui supervise.
    /// </summary>
    private static async Task<List<Upcoming>?> PreparedAsync(
        PortalDbContext db, Dictionary<Guid, string> names, Reading<NowPlaying> playing, bool supervises,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (await db.Recordings.AsNoTracking()
            .Where(r => r.AirState == PreparedAirState.Open)
            .Join(db.PlayoutItems.Include(i => i.Media).Where(i => i.Status == PlayoutStatus.Synced
                && i.DueAt <= now && i.WindowEnd > now), r => r.Id, i => i.RecordingId, (r, i) => new { r.ShowId, i.Id })
            .FirstOrDefaultAsync(cancellationToken) is { } recorded)
        {
            return await RecordedAsync(
                db, recorded.Id, names.GetValueOrDefault(recorded.ShowId), supervises, now, cancellationToken);
        }

        var show = await db.PreparedShows.AsNoTracking().FirstOrDefaultAsync(
            s => s.AirState == PreparedAirState.Open && s.StartsAt <= now && s.EndsAt > now, cancellationToken);
        var item = show is null ? null : await db.PlayoutItems.AsNoTracking().Include(i => i.Media)
            .FirstOrDefaultAsync(i => i.PreparedShowId == show.Id && i.Status == PlayoutStatus.Synced, cancellationToken);
        if (show is null || item is null)
        {
            return null;
        }

        // Le journal ne connaît que les sons finis : celui qui les suit est à l'antenne.
        var last = await db.Plays.Where(p => p.PlanItemId == item.Id).MaxAsync(p => p.MediaPosition, cancellationToken);
        var at = playing.Value?.NowPlayingTrack is { Duration: > 0 } track
            ? DateTimeOffset.FromUnixTimeSeconds(track.PlayedAt).AddSeconds(track.Duration) : now;
        at = at > now ? at : now;
        var name = show.ShowId is { } id ? names.GetValueOrDefault(id) : null;
        var upcoming = new List<Upcoming>();
        foreach (var media in item.Media.Where(m => m.Position > (last ?? -1) + 1).OrderBy(m => m.Position)
            .Take(OnAirRules.MaxUpcoming))
        {
            var isTitled = supervises || media.AudioVersionId is null;
            upcoming.Add(new(
                UpcomingSource.Planned, at.AddMilliseconds(-(media.VoiceLeadMs ?? 0)), isTitled ? media.Title : null,
                isTitled ? media.Artist : null, isTitled ? null : PlayoutSource.Show, name, null));
            at = at.AddMilliseconds(media.DurationMs - (media.VoiceLeadMs ?? 0) - (media.NextLeadMs ?? 0));
        }

        return [.. upcoming.TakeWhile(u => u.At < show.EndsAt)];
    }

    /// <summary>
    /// Parties et écrans à venir de l'émission enregistrée à l'antenne (PAD-04), à l'heure estimée avant la diffusion.
    /// </summary>
    private static async Task<List<Upcoming>> RecordedAsync(
        PortalDbContext db, Guid itemId, string? show, bool supervises, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var item = await db.PlayoutItems.AsNoTracking().Include(i => i.Media)
            .SingleAsync(i => i.Id == itemId, cancellationToken);
        return
        [
            .. item.Media.OrderBy(m => m.Position)
                .Select(m => (Media: m, At: item.Airing!.PartsAt.ElementAtOrDefault(m.Position)))
                .Where(p => p.At > now)
                .Take(OnAirRules.MaxUpcoming)
                .Select(p => new Upcoming(
                    UpcomingSource.Planned, p.At!.Value, supervises ? p.Media.Title : null, null,
                    supervises ? null : PlayoutSource.Show, show, null)),
        ];
    }

    /// <summary>
    /// Éléments de la file que seule la supervision voit avec leur titre : tout ce qui vient du plan, sauf la
    /// musique des horloges.
    /// </summary>
    private static async Task<HashSet<Guid>> UntitledAsync(
        PortalDbContext db, IReadOnlyList<PluginQueueItem> queue, CancellationToken cancellationToken)
    {
        var ids = queue.Select(i => i.PlanItemId).OfType<Guid>().ToHashSet();
        var music = await db.PlayoutItems.AsNoTracking()
            .Where(i => ids.Contains(i.Id) && i.Source == PlayoutSource.Clock)
            .Select(i => i.Id)
            .ToListAsync(cancellationToken);
        ids.ExceptWith(music);
        return ids;
    }

    /// <summary>Réservé à qui supervise : les libellés nomment des sons pas encore à l'antenne.</summary>
    private static async Task<StudioView> StudioAsync(
        PortalDbContext db,
        StudioAlerts alerts,
        StationClock clock,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var since = now - _horizon;
        var recent = await db.StudioAlerts.AsNoTracking().Where(a => a.WindowEnd > since)
            .ToListAsync(cancellationToken);
        var judged = await alerts.JudgeAsync(recent, cancellationToken);
        var markers = await db.AirEvents.AsNoTracking()
            .Where(e => e.Type == AirEventType.Marker && e.At > since)
            .OrderByDescending(e => e.At)
            .Take(MaxMarkers)
            .ToListAsync(cancellationToken);
        return new(
            [.. judged.GroupBy(s => s.Alert.PlayoutItemId)
                .Select(group => group.MaxBy(s => s.Alert.Revision)! with { TooLate = group.Any(s => s.TooLate) })
                .OrderBy(s => s.Alert.DueAt)
                .Select(s => SegmentEndpoints.ToView(s, clock))],
            [.. markers.Select(e => new MarkerView(clock.ToLocal(e.At), e.Label, e.DeviceName))]);
    }

    /// <summary>
    /// Éléments du plan dont l'heure n'est pas arrivée. Sans titre : un son pas encore à l'antenne ne se montre
    /// pas à qui n'a pas le droit de le voir.
    /// </summary>
    private static async Task<List<Upcoming>> PlannedAsync(
        PortalDbContext db,
        Dictionary<Guid, string> names,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var until = now + _horizon;
        var items = await db.PlayoutItems.AsNoTracking()
            .Where(i => (i.Status == PlayoutStatus.Planned || i.Status == PlayoutStatus.Synced)
                && i.Source != PlayoutSource.Clock // Ses titres sont dans la file de l'AutoDJ.
                && i.Issue == null && i.StudioStartedAt == null && i.DueAt >= now && i.DueAt < until)
            .OrderBy(i => i.DueAt).ThenByDescending(i => i.Priority)
            .Take(OnAirRules.MaxUpcoming * 2)
            .Select(i => new
            {
                i.Id,
                i.DueAt,
                i.Source,
                ShowId = i.RecordingId != null
                    ? db.Recordings.Where(r => r.Id == i.RecordingId).Select(r => (Guid?)r.ShowId).FirstOrDefault()
                    : db.PreparedShows.Where(s => s.Id == i.PreparedShowId).Select(s => s.ShowId).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
        var ids = items.Select(i => (Guid?)i.Id).ToList();
        var shows = await db.Segments.AsNoTracking()
            .Where(s => ids.Contains(s.PlayoutItemId))
            .Select(s => new { s.PlayoutItemId, s.ShowId })
            .ToListAsync(cancellationToken);
        var byItem = shows.ToDictionary(s => s.PlayoutItemId!.Value, s => (Guid?)s.ShowId);
        return
        [
            .. items.Select(i => new Upcoming(
                UpcomingSource.Planned, i.DueAt, null, null, i.Source,
                (byItem.TryGetValue(i.Id, out var show) ? show : i.ShowId) is { } id ? names.GetValueOrDefault(id) : null,
                i.Id)),
        ];
    }

    private static async Task<SupervisionView> SupervisionAsync(
        PortalDbContext db,
        Reading<NowPlaying> playing,
        Reading<PluginHealth> health,
        LiveSignal? desk,
        DateTimeOffset now,
        Func<DateTimeOffset?, int?> age,
        CancellationToken cancellationToken)
    {
        var collected = await db.PlayCursors.AsNoTracking()
            .Where(c => c.Source == PlayCollector.Source)
            .Select(c => c.LastSuccessAt)
            .FirstOrDefaultAsync(cancellationToken);
        var gap = await db.PlayGaps.AsNoTracking()
            .Where(g => g.Status == Core.Plays.PlayGapStatus.Open)
            .Select(g => (DateTimeOffset?)g.StartedAt)
            .FirstOrDefaultAsync(cancellationToken);
        var plan = await db.PlayoutStates.AsNoTracking().FirstOrDefaultAsync(cancellationToken);
        var devices = await db.Devices.AsNoTracking()
            .Where(d => d.PairedAt != null && d.RevokedAt == null)
            .OrderBy(d => d.Name)
            .Select(d => new { d.Id, d.Name, d.Kind, d.LastSeenAt })
            .ToListAsync(cancellationToken);
        var states = await db.ComponentStates.AsNoTracking().ToListAsync(cancellationToken);
        var checkedAt = states.FirstOrDefault(s => s.Component == Components.Portal)?.CheckedAt;
        var ids = devices.Select(d => d.Id).ToList();
        var encoders = await db.EncoderStates.AsNoTracking()
            .Where(s => ids.Contains(s.DeviceId))
            .ToDictionaryAsync(s => s.DeviceId, cancellationToken);
        return new(
            new(playing.Error is null && playing.ReadAt is not null, age(playing.ReadAt), null),
            new(health.Error is null && health.ReadAt is not null, age(health.ReadAt), health.Value?.PluginVersion),
            age(collected),
            age(gap),
            age(plan?.SentAt),
            plan?.HasChanges ?? false,
            [.. devices.Select(d => new DeviceView(
                d.Name, d.Kind == Core.Devices.DeviceKind.Encoder ? "encoder" : "antenna_live", age(d.LastSeenAt)))],
            age(checkedAt),
            [.. states.Where(s => s.Component != Components.Portal)
                .OrderBy(s => s.Component, StringComparer.Ordinal)
                .Select(s => new ComponentView(
                    s.Component, s.Status, s.Reason, s.Value, age(s.Since)!.Value, s.AlertedAt is not null))],
            [.. devices.Where(d => encoders.ContainsKey(d.Id)).Select(d =>
            {
                var state = encoders[d.Id];
                return new EncoderView(
                    d.Name, age(state.ReceivedAt)!.Value, !SupervisionRules.IsSilent(state.ReceivedAt, now),
                    state.Streaming, state.Silence, state.Clipping, state.Lufs, state.Recording, state.Standby,
                    state.Version);
            })],
            desk is null ? null : new(desk.MicOpen, desk.Title, desk.Artist));
    }
}
