using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Time;

namespace AzuraPortail.Core.Statistics;

/// <summary>Auditeurs à un instant, enregistreur de l'archive déjà retiré.</summary>
public readonly record struct AudiencePoint(DateTimeOffset At, int Listeners);

/// <param name="Average">Nulle : aucun relevé, donc « non disponible », jamais zéro.</param>
/// <param name="Taken">Relevés disponibles sur la période.</param>
/// <param name="Expected">Relevés que la période aurait dû donner.</param>
public readonly record struct AudienceMeasure(double? Average, int? Maximum, int Taken, int Expected)
{
    public double Coverage => Expected == 0 ? 0 : Math.Min(1d, (double)Taken / Expected);

    public bool IsIncomplete => Coverage < AudienceRules.CompleteCoverage;
}

/// <param name="Average">Moyenne des moyennes des semaines retenues, nulle si aucune ne l'est.</param>
/// <param name="Weeks">Semaines retenues : celles couvertes à moitié au moins.</param>
public readonly record struct AudienceReference(double? Average, int Weeks);

/// <summary>Règles des statistiques d'audience (PIL-01).</summary>
public static class AudienceRules
{
    /// <summary>Rythme du relevé des connectés.</summary>
    public static readonly TimeSpan SampleInterval = TimeSpan.FromSeconds(30);

    public const double CompleteCoverage = 0.9;

    public const double ComparableCoverage = 0.5;

    public const int DefaultWeeks = 4;

    public const int MaxWeeks = 12;

    /// <param name="points">Relevés triés par instant.</param>
    public static AudienceMeasure Measure(IReadOnlyList<AudiencePoint> points, DateTimeOffset start, DateTimeOffset end)
    {
        // Heures locales tombées dans l'heure supprimée : il n'y a rien à mesurer.
        if (end <= start)
        {
            return new(null, null, 0, 0);
        }

        var expected = Math.Max(1, (int)((end - start).Ticks / SampleInterval.Ticks));
        int taken = 0, maximum = 0;
        long total = 0;
        for (var i = FirstAtOrAfter(points, start); i < points.Count && points[i].At < end; i++)
        {
            taken++;
            total += points[i].Listeners;
            maximum = Math.Max(maximum, points[i].Listeners);
        }

        if (taken > 0)
        {
            return new((double)total / taken, maximum, taken, expected);
        }

        // Plus court que le rythme du relevé : aucun n'est tombé dedans, le plus proche vaut pour lui.
        if (end - start < SampleInterval && Nearest(points, start, end) is { } near)
        {
            return new(near.Listeners, near.Listeners, 1, expected);
        }

        return new(null, null, 0, expected);
    }

    /// <summary>Même jour de semaine et mêmes heures locales, tant de semaines plus tôt.</summary>
    public static (DateTimeOffset Start, DateTimeOffset End) WeeksBefore(
        StationClock clock, DateTimeOffset start, DateTimeOffset end, int weeks)
    {
        return (Shift(start), Shift(end));

        DateTimeOffset Shift(DateTimeOffset instant)
        {
            var local = clock.ToLocal(instant).DateTime;
            return clock.Resolve(DateOnly.FromDateTime(local).AddDays(-7 * weeks), TimeOnly.FromDateTime(local)).Utc;
        }
    }

    public static AudienceReference Reference(IEnumerable<AudienceMeasure> previous)
    {
        var kept = previous.Where(m => m.Average is not null && m.Coverage >= ComparableCoverage)
            .Select(m => m.Average!.Value)
            .ToList();
        return new(kept.Count == 0 ? null : kept.Average(), kept.Count);
    }

    /// <summary>
    /// Tranches d'une heure d'une journée. L'heure sautée disparaît, l'heure répétée dure deux heures réelles.
    /// </summary>
    public static IEnumerable<(int Hour, DateTimeOffset Start, DateTimeOffset End)> Hours(
        StationClock clock, DateOnly date)
    {
        for (var hour = 0; hour < 24; hour++)
        {
            var start = clock.Resolve(date, new TimeOnly(hour, 0)).Utc;
            var end = hour == 23
                ? clock.DayOf(date).EndUtc
                : clock.Resolve(date, new TimeOnly(hour + 1, 0)).Utc;
            if (end > start)
            {
                yield return (hour, start, end);
            }
        }
    }

    private static ListenerReading? Nearest(
        IReadOnlyList<AudiencePoint> points, DateTimeOffset start, DateTimeOffset end)
    {
        var from = FirstAtOrAfter(points, start - AdProofRules.SampleReach);
        return AdProofRules.Nearest(
            points.Skip(from).TakeWhile(p => p.At <= end + AdProofRules.SampleReach)
                .Select(p => new ListenerReading(p.At, p.Listeners, false)),
            start,
            end);
    }

    private static int FirstAtOrAfter(IReadOnlyList<AudiencePoint> points, DateTimeOffset instant)
    {
        int low = 0, high = points.Count;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (points[middle].At < instant)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }
}
