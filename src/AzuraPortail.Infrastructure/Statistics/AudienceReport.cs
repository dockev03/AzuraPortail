using AzuraPortail.Core.Access;
using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Statistics;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Archive;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Statistics;

public static class AudienceView
{
    /// <summary>Créneaux de la grille publiée à l'époque.</summary>
    public const string Show = "show";

    /// <summary>Passages de chroniques prouvés par le journal.</summary>
    public const string Segment = "segment";

    /// <summary>Tranches d'une heure, sur toute la station.</summary>
    public const string Hour = "hour";

    public static bool IsKnown(string view) => view is Show or Segment or Hour;
}

/// <param name="Start">Heure de la station.</param>
/// <param name="Label">Nom de l'émission, titre de la chronique ; vide pour une tranche horaire.</param>
/// <param name="Delta">Écart à la référence, en auditeurs.</param>
public sealed record AudienceRow(
    DateTimeOffset Start,
    DateTimeOffset End,
    Guid? ShowId,
    string? Label,
    double? Average,
    int? Maximum,
    int Taken,
    int Expected,
    bool Incomplete,
    double? Reference,
    int ReferenceWeeks,
    double? Delta);

/// <summary>Audience par émission, chronique ou tranche (PIL-01), d'après les seuls relevés du portail.</summary>
public sealed class AudienceReport(PortalDbContext db, ArchiveAccess schedule, TimeProvider timeProvider)
{
    public const int MaxDays = 92;

    private readonly record struct Unit(DateTimeOffset Start, DateTimeOffset End, Guid? ShowId, string? Label);

    public async Task<IReadOnlyList<AudienceRow>> BuildAsync(
        StationClock clock,
        EffectiveRights rights,
        string view,
        DateOnly from,
        DateOnly to,
        int weeks,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var start = clock.DayOf(from).StartUtc;
        var end = clock.DayOf(to).EndUtc;
        var units = view switch
        {
            AudienceView.Show => await ShowsAsync(clock, start, end < now ? end : now, cancellationToken),
            AudienceView.Segment => await SegmentsAsync(start, end, cancellationToken),
            _ => Hours(clock, from, to),
        };
        units = [.. units
            .Where(u => u.Start >= start && u.Start < end && u.Start < now
                && (u.ShowId is not { } show || rights.Allows(PortalAction.Statistics, AccessLevel.Read, show)))
            .Select(u => u.End > now ? u with { End = now } : u)
            .OrderBy(u => u.Start)];
        if (units.Count == 0)
        {
            return [];
        }

        // Une chronique peut finir après la période : les relevés sont lus jusqu'au dernier passage.
        var points = await PointsAsync(
            clock.DayOf(from.AddDays((-7 * weeks) - 1)).StartUtc,
            units.Max(u => u.End) + AdProofRules.SampleReach,
            cancellationToken);
        return [.. units.Select(Row)];

        AudienceRow Row(Unit unit)
        {
            var measure = AudienceRules.Measure(points, unit.Start, unit.End);
            var reference = AudienceRules.Reference(Enumerable.Range(1, weeks).Select(week =>
            {
                var (before, after) = AudienceRules.WeeksBefore(clock, unit.Start, unit.End, week);
                return AudienceRules.Measure(points, before, after);
            }));
            return new(
                clock.ToLocal(unit.Start),
                clock.ToLocal(unit.End),
                unit.ShowId,
                unit.Label,
                Round(measure.Average),
                measure.Maximum,
                measure.Taken,
                measure.Expected,
                measure.IsIncomplete,
                Round(reference.Average),
                reference.Weeks,
                measure.Average is { } value && reference.Average is { } usual ? Round(value - usual) : null);
        }
    }

    /// <summary>Une seule période, comparée aux mêmes heures des semaines précédentes (PIL-05).</summary>
    public async Task<(AudienceMeasure Measure, AudienceReference Reference)> MeasureAsync(
        StationClock clock,
        DateTimeOffset start,
        DateTimeOffset end,
        int weeks,
        CancellationToken cancellationToken)
    {
        var points = await PointsAsync(
            clock.DayOf(clock.DateOf(start).AddDays((-7 * weeks) - 1)).StartUtc,
            end + AdProofRules.SampleReach,
            cancellationToken);
        return (AudienceRules.Measure(points, start, end), AudienceRules.Reference(
            Enumerable.Range(1, weeks).Select(week =>
            {
                var (before, after) = AudienceRules.WeeksBefore(clock, start, end, week);
                return AudienceRules.Measure(points, before, after);
            })));
    }

    private static double? Round(double? value) =>
        value is { } number ? Math.Round(number, 1, MidpointRounding.AwayFromZero) : null;

    private static List<Unit> Hours(StationClock clock, DateOnly from, DateOnly to) =>
    [
        .. Enumerable.Range(0, to.DayNumber - from.DayNumber + 1)
            .SelectMany(day => AudienceRules.Hours(clock, from.AddDays(day)))
            .Select(hour => new Unit(hour.Start, hour.End, null, null)),
    ];

    private async Task<List<Unit>> ShowsAsync(
        StationClock clock, DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken)
    {
        if (end <= start)
        {
            return [];
        }

        // La veille et le lendemain : un créneau à cheval sur minuit garde ses vraies bornes.
        var blocks = await schedule.BlocksAsync(
            clock, new(start.AddDays(-1), end.AddDays(1)), cancellationToken);
        var names = await ShowNamesAsync(cancellationToken);

        // Une republication coupe un créneau en deux : les morceaux jointifs sont recollés.
        var merged = new List<Unit>();
        foreach (var block in blocks.Where(b => b.ShowId is not null).OrderBy(b => b.ShowId).ThenBy(b => b.Span.Start))
        {
            if (merged.Count > 0 && merged[^1].ShowId == block.ShowId && merged[^1].End >= block.Span.Start)
            {
                merged[^1] = merged[^1] with { End = block.Span.End };
            }
            else
            {
                merged.Add(new(
                    block.Span.Start, block.Span.End, block.ShowId, names.GetValueOrDefault(block.ShowId!.Value)));
            }
        }

        return merged;
    }

    private async Task<List<Unit>> SegmentsAsync(
        DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken)
    {
        var aired = await db.Segments.AsNoTracking()
            .Where(s => s.PlayoutItemId != null)
            .Join(
                db.Plays.Where(p => p.StartedAt >= start.AddDays(-1) && p.StartedAt < end.AddDays(1)),
                s => s.PlayoutItemId,
                p => p.PlanItemId,
                (s, p) => new { s.Id, s.ShowId, s.Title, p.StartedAt, p.EndedAt })
            .ToListAsync(cancellationToken);
        return
        [
            .. aired.GroupBy(a => (a.Id, a.ShowId, a.Title)).Select(g => new Unit(
                g.Min(a => a.StartedAt), g.Max(a => a.EndedAt), g.Key.ShowId, g.Key.Title)),
        ];
    }

    private async Task<Dictionary<Guid, string>> ShowNamesAsync(CancellationToken cancellationToken) =>
        await db.Shows.AsNoTracking().IgnoreQueryFilters()
            .ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);

    /// <summary>Relevés du portail, enregistreur retiré.</summary>
    internal async Task<List<AudiencePoint>> PointsAsync(
        DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        var samples = await db.ListenerSamples.AsNoTracking()
            .Where(s => s.At >= from && s.At < to)
            .OrderBy(s => s.At)
            .Select(s => new { s.At, s.Listeners, s.IsRecorderListening })
            .ToListAsync(cancellationToken);

        // Relevés antérieurs à la note de l'enregistreur : les trous de l'archive le disent, sinon on le retire.
        var gaps = samples.Any(s => s.IsRecorderListening is null)
            ? await db.ArchiveGaps.AsNoTracking()
                .Where(g => g.StartedAt < to && (g.EndedAt == null || g.EndedAt > from))
                .Select(g => new RecorderGap(g.StartedAt, g.EndedAt, g.Cause))
                .ToListAsync(cancellationToken)
            : [];
        var points = new List<AudiencePoint>(samples.Count);
        foreach (var sample in samples)
        {
            var recording = sample.IsRecorderListening
                ?? AdProofRules.IsRecorderListening(gaps, sample.At, sample.At);
            if (AdProofRules.Listeners(sample.Listeners, recording) is { } listeners)
            {
                points.Add(new(sample.At, listeners));
            }
        }

        return points;
    }
}
