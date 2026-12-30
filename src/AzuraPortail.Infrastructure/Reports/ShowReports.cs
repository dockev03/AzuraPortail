using AzuraPortail.Core.Music;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Plays;
using AzuraPortail.Core.Reports;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Core.Statistics;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Devices;
using AzuraPortail.Infrastructure.Music;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Statistics;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Reports;

/// <summary>Créneau d'émission de la grille publiée.</summary>
public sealed record ShowBlock(
    Guid Key, DateOnly Date, Guid ShowId, bool IsLive, DateTimeOffset Start, DateTimeOffset End);

/// <summary>Un passage du journal, avec ce que le portail sait en dire.</summary>
public sealed record ReportLine(DateTimeOffset At, TimeSpan? Duration, string Title, string Artist, string Kind);

public static class ReportLineKind
{
    public const string Music = "music";
    public const string Portal = "portal";

    /// <summary>Saisi par l'auteur d'une émission enregistrée (QO-15).</summary>
    public const string Declared = "declared";

    public const string Unknown = "unknown";
    public const string LiveWithoutDetail = "live";
}

/// <param name="Kind">Élément manqué ou coupé, trou d'archive ou de collecte.</param>
public sealed record ReportIncident(DateTimeOffset At, DateTimeOffset? Until, string Kind, string Detail);

public static class ReportIncidentKind
{
    public const string Missed = "missed";
    public const string Partial = "partial";
    public const string Archive = "archive";
    public const string Collect = "collect";
}

public static class ReportMissingKind
{
    public const string Studio = "studio";
    public const string Collect = "collect";
    public const string NoLive = "no_live";
    public const string Unjudged = "unjudged";
    public const string Mic = "mic";
    public const string Listeners = "listeners";
}

/// <param name="Since">Pour le studio et la collecte : dernier instant connu comme complet.</param>
public sealed record ReportMissing(string Kind, DateTimeOffset? Since = null, TimeSpan? Tracked = null);

/// <param name="Lives">Directs constatés pendant le créneau ; fin nulle : encore en cours.</param>
/// <param name="Talk">Nul hors direct.</param>
public sealed record ShowReportData(
    ShowBlock Block,
    StationClock Clock,
    string Station,
    string? Slogan,
    string Show,
    IReadOnlyList<(DateTimeOffset Start, DateTimeOffset? End)> Lives,
    IReadOnlyList<ReportLine> Lines,
    IReadOnlyList<(DateTimeOffset At, string? Label)> Markers,
    IReadOnlyList<ReportIncident> Incidents,
    TalkTime? Talk,
    AudienceMeasure Audience,
    AudienceReference Reference,
    IReadOnlyList<ReportMissing> Missing);

/// <summary>Rassemble le rapport d'une émission (PIL-05) à partir de ce qui est prouvé à cet instant.</summary>
public sealed class ShowReports(PortalDbContext db, AudienceReport audience, TimeProvider timeProvider)
{
    private static readonly string[] _followed =
        [PlayoutSource.AdBreak, PlayoutSource.Segment, PlayoutSource.VoiceTrack, PlayoutSource.Fallback, PlayoutSource.Show];

    /// <summary>
    /// Créneaux « direct » et « enregistré » commencés dans la période, chacun lu dans la grille en vigueur à son
    /// début : une republication pendant l'émission ne le dédouble pas.
    /// </summary>
    public async Task<IReadOnlyList<ShowBlock>> BlocksAsync(
        StationClock clock, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var published = await db.ScheduleVersions.AsNoTracking()
            .Where(v => v.Status == ScheduleStatus.Published && v.PublishedAt < clock.DayOf(to).EndUtc)
            .OrderBy(v => v.PublishedAt)
            .Select(v => new { v.Id, v.PublishedAt })
            .ToListAsync(cancellationToken);
        var blocks = new List<ShowBlock>();
        for (var i = 0; i < published.Count; i++)
        {
            var since = published[i].PublishedAt!.Value;
            var until = i + 1 < published.Count ? published[i + 1].PublishedAt!.Value : DateTimeOffset.MaxValue;
            if (until <= clock.DayOf(from).StartUtc)
            {
                continue;
            }

            var id = published[i].Id;
            var version = await db.ScheduleVersions.AsNoTracking()
                .Include(v => v.Slots).Include(v => v.Exceptions).AsSplitQuery()
                .SingleAsync(v => v.Id == id, cancellationToken);
            blocks.AddRange(ScheduleRules.Airings(version.ToContent(), clock, from, to)
                .Where(b => b.Planned.ShowId is not null && b.Planned.Kind != ScheduleKind.Music
                    && b.Planned.Date >= from && b.Planned.Date <= to
                    && b.StartUtc >= since && b.StartUtc < until)
                .Select(b => new ShowBlock(
                    b.Planned.Key, b.Planned.Date, b.Planned.ShowId!.Value, b.Planned.Kind == ScheduleKind.Live,
                    b.StartUtc, b.EndUtc)));
        }

        return [.. blocks.OrderBy(b => b.Start)];
    }

    /// <summary>Dernière lecture complète d'une source de passages.</summary>
    public async Task<DateTimeOffset?> CursorAsync(string source, CancellationToken cancellationToken) =>
        await db.PlayCursors.AsNoTracking().Where(c => c.Source == source)
            .Select(c => c.LastSuccessAt)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>Éléments du plan prévus pendant le créneau et pas encore jugés.</summary>
    public Task<int> UnjudgedAsync(ShowBlock block, CancellationToken cancellationToken) =>
        db.PlayoutItems.AsNoTracking().CountAsync(
            i => i.DueAt >= block.Start && i.DueAt < block.End && _followed.Contains(i.Source)
                && (i.Status == PlayoutStatus.Planned || i.Status == PlayoutStatus.Synced),
            cancellationToken);

    public async Task<ShowReportData> BuildAsync(
        StationClock clock, ShowBlock block, CancellationToken cancellationToken)
    {
        var station = await db.Stations.AsNoTracking().OrderBy(s => s.CreatedAt)
            .Select(s => new { s.Id, s.Name, s.Slogan })
            .FirstAsync(cancellationToken);
        var show = await db.Shows.AsNoTracking().IgnoreQueryFilters()
            .Where(s => s.Id == block.ShowId)
            .Select(s => s.Name)
            .SingleAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        var window = new TimeRange(block.Start, block.End < now ? block.End : now);

        var lives = await db.LiveSessions.AsNoTracking()
            .Where(s => s.StartedAt < window.End && (s.EndedAt == null || s.EndedAt > window.Start))
            .OrderBy(s => s.StartedAt)
            .Select(s => new { s.StartedAt, s.EndedAt })
            .ToListAsync(cancellationToken);
        var markers = await db.AirEvents.AsNoTracking()
            .Where(e => e.Type == AirEventType.Marker && e.At >= window.Start && e.At < window.End)
            .OrderBy(e => e.At)
            .Select(e => new { e.At, e.Label })
            .ToListAsync(cancellationToken);

        var missing = new List<ReportMissing>();
        await CompletenessAsync(StudioJournal.Source, ReportMissingKind.Studio, block.IsLive);
        await CompletenessAsync("azuracast", ReportMissingKind.Collect, expected: true);
        if (block.IsLive && lives.Count == 0)
        {
            missing.Add(new(ReportMissingKind.NoLive));
        }

        if (await UnjudgedAsync(block, cancellationToken) > 0)
        {
            missing.Add(new(ReportMissingKind.Unjudged));
        }

        TalkTime? talk = null;
        if (block.IsLive)
        {
            var spans = await db.StudioSpans.AsNoTracking()
                .Where(s => s.StartedAt < window.End && s.EndedAt > window.Start)
                .Select(s => new { s.StartedAt, s.EndedAt, s.MicOpen })
                .ToListAsync(cancellationToken);
            talk = ShowReportRules.Talk(
                spans.Select(s => (new TimeRange(s.StartedAt, s.EndedAt), s.MicOpen)), window);
            if (window.Length - talk.Value.Tracked > ShowReportRules.MicTolerance)
            {
                missing.Add(new(ReportMissingKind.Mic, Tracked: talk.Value.Tracked));
            }
        }

        var (measure, reference) = await audience.MeasureAsync(
            clock, window.Start, window.End, AudienceRules.DefaultWeeks, cancellationToken);
        if (measure.IsIncomplete)
        {
            missing.Add(new(ReportMissingKind.Listeners));
        }

        return new(
            block,
            clock,
            station.Name,
            station.Slogan,
            show,
            [.. lives.Select(l => (l.StartedAt, l.EndedAt))],
            await LinesAsync(station.Id, window, cancellationToken),
            [.. markers.Select(m => (m.At, m.Label))],
            await IncidentsAsync(window, cancellationToken),
            talk,
            measure,
            reference,
            missing);

        async Task CompletenessAsync(string source, string kind, bool expected)
        {
            if (expected && await CursorAsync(source, cancellationToken) is var at && !(at >= window.End))
            {
                missing.Add(new(kind, at));
            }
        }
    }

    private async Task<List<ReportLine>> LinesAsync(
        Guid stationId, TimeRange window, CancellationToken cancellationToken)
    {
        var tracks = await db.Tracks.AsNoTracking().Where(t => t.StationId == stationId)
            .ToListAsync(cancellationToken);

        // Un titre commencé avant l'heure prévue couvre le début de l'émission.
        var heard = (await PlayHistory.LoadAsync(
                db, stationId, window.Start.AddHours(-1), window.End, tracks, cancellationToken))
            // Un titre déclaré de durée inconnue finit là où il commence.
            .Where(h => (h.Play.EndedAt > window.Start || h.Play.StartedAt >= window.Start) && h.Kind != HeardKind.Ignored)
            .ToList();
        var items = heard.Select(h => h.Play.PlanItemId).OfType<Guid>().Distinct().ToList();
        var sounds = (await db.PlayoutItemMedia.AsNoTracking()
                .Where(m => items.Contains(m.ItemId))
                .ToListAsync(cancellationToken))
            .ToDictionary(m => (m.ItemId, m.Position));
        return [.. heard.Select(h => Line(h.Play, h.Kind, h.Track, h.Declared))];

        ReportLine Line(Play play, HeardKind kind, Track? track, bool declared)
        {
            var sound = play is { PlanItemId: { } item, MediaPosition: { } position }
                ? sounds.GetValueOrDefault((item, position))
                : null;
            var type = kind switch
            {
                _ when declared => ReportLineKind.Declared,
                HeardKind.Track => ReportLineKind.Music,
                HeardKind.Portal => ReportLineKind.Portal,
                _ when play is { Origin: PlayOrigin.H24, Live: true, MediaRef: null } =>
                    ReportLineKind.LiveWithoutDetail,
                _ => ReportLineKind.Unknown,
            };
            return new(
                play.StartedAt,
                declared && track is null ? null : play.EndedAt - play.StartedAt,
                track?.Title ?? play.Title ?? sound?.Title ?? string.Empty,
                track?.Artist ?? play.Artist ?? sound?.Artist ?? string.Empty,
                type);
        }
    }

    private async Task<List<ReportIncident>> IncidentsAsync(TimeRange window, CancellationToken cancellationToken)
    {
        var items = await db.PlayoutItems.AsNoTracking()
            .Where(i => i.DueAt >= window.Start && i.DueAt < window.End && _followed.Contains(i.Source)
                && (i.Status == PlayoutStatus.Missed || i.Status == PlayoutStatus.Partial))
            .Select(i => new { i.DueAt, i.Status, i.Label })
            .ToListAsync(cancellationToken);
        var archive = await db.ArchiveGaps.AsNoTracking()
            .Where(g => g.StartedAt < window.End && (g.EndedAt == null || g.EndedAt > window.Start))
            .ToListAsync(cancellationToken);
        var collect = await db.PlayGaps.AsNoTracking()
            .Where(g => g.Status != PlayGapStatus.Filled
                && g.StartedAt < window.End && (g.EndedAt == null || g.EndedAt > window.Start))
            .ToListAsync(cancellationToken);
        return
        [
            .. items.Select(i => new ReportIncident(
                    i.DueAt,
                    null,
                    i.Status == PlayoutStatus.Missed ? ReportIncidentKind.Missed : ReportIncidentKind.Partial,
                    i.Label))
                .Concat(archive.Select(g => new ReportIncident(
                    g.StartedAt, g.EndedAt, ReportIncidentKind.Archive, g.Cause)))
                .Concat(collect.Select(g => new ReportIncident(
                    g.StartedAt, g.EndedAt, ReportIncidentKind.Collect, string.Empty)))
                .OrderBy(i => i.At),
        ];
    }
}
