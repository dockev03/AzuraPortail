using AzuraPortail.Core.Time;

namespace AzuraPortail.Core.Statistics;

/// <summary>Durée couverte par un agrégat (PIL-06).</summary>
public static class StatSpan
{
    public const string Day = "day";

    /// <summary>Du lundi au dimanche.</summary>
    public const string Week = "week";

    public const string Month = "month";

    public static readonly string[] All = [Day, Week, Month];

    public static DateOnly StartOf(string span, DateOnly date) => span switch
    {
        Week => date.AddDays(-(((int)date.DayOfWeek + 6) % 7)),
        Month => new(date.Year, date.Month, 1),
        _ => date,
    };

    public static DateOnly Next(string span, DateOnly start) => span switch
    {
        Week => start.AddDays(7),
        Month => start.AddMonths(1),
        _ => start.AddDays(1),
    };
}

public static class StatStatus
{
    public const string Collected = "collected";

    /// <summary>Trou définitif, signalé et jamais comblé.</summary>
    public const string Missing = "missing";
}

/// <summary>Pourquoi une période manque.</summary>
public static class StatCause
{
    /// <summary>AzuraCast ne garde plus ces écoutes : la collecte est restée arrêtée trop longtemps.</summary>
    public const string Expired = "expired";

    /// <summary>Le portail a vu des auditeurs, mais AzuraCast a effacé leurs écoutes.</summary>
    public const string Purged = "purged";

    /// <summary>Aucune écoute, et rien ne prouve qu'AzuraCast relevait : ce n'est pas un zéro.</summary>
    public const string Unproven = "unproven";
}

/// <summary>
/// Audience d'une période terminée, calculée par AzuraCast et archivée au portail (PIL-06). Des totaux seulement.
/// Les auditeurs uniques de deux périodes ne s'additionnent pas : la même personne y compterait deux fois.
/// </summary>
public sealed class ListenerStatPeriod : StationEntity
{
    /// <summary>Émission ou chronique ; nul : toute la station.</summary>
    public Guid? ShowId { get; init; }

    public required string Span { get; init; }

    /// <summary>Premier jour, en heure de la station.</summary>
    public required DateOnly StartsOn { get; init; }

    public required string Status { get; init; }

    public string? Cause { get; init; }

    /// <summary>
    /// Part de la période, de 0 à 1, où le portail a vu AzuraCast relever ses auditeurs. Basse avec des chiffres :
    /// ils viennent bien d'AzuraCast, mais rien ne prouve qu'ils soient complets.
    /// </summary>
    public required double Coverage { get; init; }

    /// <summary>Temps d'antenne mesuré : la période, ou les seuls passages de l'émission.</summary>
    public required long AirSeconds { get; init; }

    /// <summary>Appareils distincts (adresse et navigateur). Nul, comme les suivants : période manquante.</summary>
    public int? Listeners { get; init; }

    public int? Connections { get; init; }

    public long? ListenSeconds { get; init; }

    /// <summary>Robots reconnus par AzuraCast, absents des autres totaux.</summary>
    public int? BotListeners { get; init; }

    public int? BotConnections { get; init; }

    public long? BotSeconds { get; init; }

    public List<ListenerStatLine> Lines { get; init; } = [];
}

/// <summary>Répartition d'une période : pays, région, ville, appareil, système, client, robot.</summary>
public sealed class ListenerStatLine : StationEntity
{
    public const int MaxValueLength = 255;

    public Guid PeriodId { get; init; }

    public required string Dimension { get; init; }

    /// <summary>Code du pays, pour une région ou une ville.</summary>
    public string? Country { get; init; }

    /// <summary>Région, pour une ville.</summary>
    public string? Region { get; init; }

    /// <summary>Vide : inconnu d'AzuraCast.</summary>
    public required string Value { get; init; }

    public required int Listeners { get; init; }

    public required int Connections { get; init; }

    public required long ListenSeconds { get; init; }
}

/// <summary>Morceau d'antenne à mesurer. Fin exclue.</summary>
public readonly record struct StatWindow(DateTimeOffset From, DateTimeOffset To);

public static class ListenerStatRules
{
    /// <summary>En dessous, un mois ne peut plus être calculé, ou une panne de quelques jours fait un trou.</summary>
    public const int MinKeepDays = 35;

    /// <summary>
    /// Premier jour qu'AzuraCast garde encore en entier. Un jour de marge : il efface d'après le début de l'écoute,
    /// donc aussi celles commencées la veille au soir.
    /// </summary>
    public static DateOnly FirstKept(StationClock clock, int keepDays, int maxDays) =>
        clock.DateOf(clock.UtcNow.AddDays(-(keepDays == 0 ? maxDays : Math.Min(keepDays, maxDays)))).AddDays(2);

    /// <summary>Périodes, coupées aux bornes, réunies et arrondies à la seconde.</summary>
    public static IReadOnlyList<StatWindow> Clip(
        IEnumerable<StatWindow> windows, DateTimeOffset start, DateTimeOffset end)
    {
        var merged = new List<StatWindow>();
        foreach (var window in windows
            .Select(w => new StatWindow(Second(w.From < start ? start : w.From), Second(w.To > end ? end : w.To)))
            .Where(w => w.To > w.From)
            .OrderBy(w => w.From))
        {
            if (merged.Count > 0 && window.From <= merged[^1].To)
            {
                merged[^1] = merged[^1] with { To = window.To > merged[^1].To ? window.To : merged[^1].To };
            }
            else
            {
                merged.Add(window);
            }
        }

        return merged;
    }

    /// <summary>Part des relevés attendus que le portail a bien faits.</summary>
    public static double Coverage(IReadOnlyList<AudiencePoint> points, IReadOnlyList<StatWindow> windows)
    {
        int taken = 0, expected = 0;
        foreach (var window in windows)
        {
            var measure = AudienceRules.Measure(points, window.From, window.To);
            taken += Math.Min(measure.Taken, measure.Expected);
            expected += measure.Expected;
        }

        return expected == 0 ? 0 : (double)taken / expected;
    }

    /// <summary>Raison de ne pas croire la réponse d'AzuraCast, ou nul si elle peut être gardée.</summary>
    /// <param name="since">Plus ancienne écoute encore dans AzuraCast.</param>
    /// <param name="connections">Écoutes trouvées, robots compris.</param>
    public static string? Doubt(
        IReadOnlyList<AudiencePoint> points,
        IReadOnlyList<StatWindow> windows,
        DateTimeOffset? since,
        int connections,
        double coverage)
    {
        if ((since is null || since > windows[0].From) && windows.Any(window =>
            AudienceRules.Measure(points, window.From, since < window.To ? since.Value : window.To).Maximum > 0))
        {
            return StatCause.Purged;
        }

        return connections == 0 && coverage < AudienceRules.CompleteCoverage ? StatCause.Unproven : null;
    }

    private static DateTimeOffset Second(DateTimeOffset instant) =>
        new(instant.UtcTicks - (instant.UtcTicks % TimeSpan.TicksPerSecond), TimeSpan.Zero);
}
