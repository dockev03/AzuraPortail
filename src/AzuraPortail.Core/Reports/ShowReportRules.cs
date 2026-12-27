namespace AzuraPortail.Core.Reports;

public readonly record struct TimeRange(DateTimeOffset Start, DateTimeOffset End)
{
    public TimeSpan Length => End > Start ? End - Start : TimeSpan.Zero;
}

/// <param name="Open">Durée micro ouvert.</param>
/// <param name="Tracked">Durée pendant laquelle le studio a annoncé son micro ; zéro : non disponible.</param>
public readonly record struct TalkTime(TimeSpan Open, TimeSpan Tracked);

/// <summary>Règles du rapport d'émission (PIL-05). Tout est en instants réels.</summary>
public static class ShowReportRules
{
    /// <summary>Le temps que les derniers passages arrivent.</summary>
    public static readonly TimeSpan MinDelay = TimeSpan.FromMinutes(5);

    /// <summary>Au-delà, le rapport part avec ce qui manque.</summary>
    public static readonly TimeSpan MaxDelay = TimeSpan.FromHours(2);

    /// <summary>Après un arrêt du worker, les créneaux plus anciens ne sont plus envoyés.</summary>
    public static readonly TimeSpan Lookback = TimeSpan.FromHours(6);

    /// <summary>En deçà, un défaut de suivi du micro n'est pas signalé.</summary>
    public static readonly TimeSpan MicTolerance = TimeSpan.FromMinutes(1);

    /// <param name="collectedAt">Dernière lecture réussie d'AzuraCast.</param>
    /// <param name="studioCompleteAt">Dernier instant où le studio n'avait plus rien à envoyer.</param>
    /// <param name="isLive">Créneau en direct : seul cas où le studio est attendu.</param>
    /// <param name="hasUnjudged">Un élément prévu au plan n'est pas encore jugé.</param>
    public static bool IsDue(
        DateTimeOffset end,
        DateTimeOffset now,
        bool isLive,
        DateTimeOffset? collectedAt,
        DateTimeOffset? studioCompleteAt,
        bool hasUnjudged)
    {
        if (now < end + MinDelay || now > end + Lookback)
        {
            return false;
        }

        return now >= end + MaxDelay
            || (collectedAt >= end && (!isLive || studioCompleteAt >= end) && !hasUnjudged);
    }

    public static TalkTime Talk(IEnumerable<(TimeRange Span, bool MicOpen)> spans, TimeRange window)
    {
        var kept = spans.ToList();
        return new(
            Covered(kept.Where(s => s.MicOpen).Select(s => s.Span), window),
            Covered(kept.Select(s => s.Span), window));
    }

    /// <summary>Durée couverte dans la fenêtre ; deux périodes qui se recouvrent ne comptent qu'une fois.</summary>
    private static TimeSpan Covered(IEnumerable<TimeRange> spans, TimeRange window)
    {
        var total = TimeSpan.Zero;
        var reached = window.Start;
        foreach (var span in spans.OrderBy(s => s.Start))
        {
            var start = span.Start > reached ? span.Start : reached;
            var end = span.End < window.End ? span.End : window.End;
            if (end > start)
            {
                total += end - start;
                reached = end;
            }
        }

        return total;
    }
}
