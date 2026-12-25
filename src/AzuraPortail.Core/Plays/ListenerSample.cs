namespace AzuraPortail.Core.Plays;

/// <summary>
/// Auditeurs relevés dans AzuraCast, une fois par minute, direct compris. Le studio ne les connaît pas : c'est la
/// seule source pour un passage en direct (PUB-09).
/// </summary>
public sealed class ListenerSample : StationEntity
{
    /// <summary>Au-delà, le relevé ne dit plus rien de l'instant cherché.</summary>
    public static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(60);

    public required DateTimeOffset At { get; init; }

    public required int Listeners { get; init; }

    /// <summary>AzuraCast voyait un direct.</summary>
    public required bool Live { get; init; }

    /// <summary>L'enregistreur de l'archive écoutait : il compte pour un auditeur, à déduire.</summary>
    public required bool Recorder { get; init; }

    /// <summary>Relevé le plus proche de l'instant, à une minute près. <paramref name="liveOnly"/> : en direct.</summary>
    public static ListenerSample? Nearest(
        IEnumerable<ListenerSample> samples, DateTimeOffset instant, bool liveOnly = false) =>
        samples.Where(s => (!liveOnly || s.Live) && (s.At - instant).Duration() <= Tolerance)
            .OrderBy(s => (s.At - instant).Duration())
            .ThenBy(s => s.At)
            .FirstOrDefault();

    /// <summary>Sans l'enregistreur, jamais sous zéro.</summary>
    public static int Audience(int listeners, ListenerSample? sample) =>
        sample is { Recorder: true } ? Math.Max(0, listeners - 1) : listeners;
}
