using System.Text.Json.Serialization;

namespace AzuraPortail.Core.Music;

/// <summary>
/// Points de repère d'un titre (MUS-06), en millisecondes depuis le début du fichier. Nul : non saisi. Les fondus
/// sont des durées. Les cinq premiers vivent dans AzuraCast, l'intro et l'outro dans le portail.
/// </summary>
/// <param name="StartNextMs">Moment où le titre suivant commence.</param>
/// <param name="IntroEndMs">Fin de l'intro : la voix de l'animateur doit s'être tue.</param>
/// <param name="OutroStartMs">Début de l'outro : l'animateur peut reprendre.</param>
public sealed record CuePoints(
    int? CueInMs = null,
    int? CueOutMs = null,
    int? FadeInMs = null,
    int? FadeOutMs = null,
    int? StartNextMs = null,
    int? IntroEndMs = null,
    int? OutroStartMs = null)
{
    public const int MaxFadeMs = 30_000;

    /// <summary>Sous cette durée jouée, une faute de frappe est plus probable qu'un choix.</summary>
    public const int MinAiredMs = 1000;

    /// <summary>Un seul de ces points suffit à ce qu'AzuraCast n'applique plus AutoCue au titre.</summary>
    [JsonIgnore]
    public bool HasAirPoint =>
        CueInMs is not null || CueOutMs is not null || FadeInMs is not null || FadeOutMs is not null
        || StartNextMs is not null;

    /// <summary>Sans l'intro ni l'outro. Une méthode : une propriété se contiendrait elle-même en JSON.</summary>
    public CuePoints ForAir() => this with { IntroEndMs = null, OutroStartMs = null };

    /// <summary>
    /// Durée réellement à l'antenne : de l'entrée au départ du titre suivant. Lue comme AzuraCast 0.24.3 le fait :
    /// un point hors du fichier ou dans le désordre est ignoré.
    /// </summary>
    public int AiredMs(int lengthMs)
    {
        var (start, end) = Range(lengthMs);
        var fadeStart = FadeOutMs is { } fade && fade <= end ? end - fade : end;
        var next = StartNextMs is { } at && at >= start && at <= end ? Math.Min(at, fadeStart) : fadeStart;
        return Math.Max(0, next - start);
    }

    /// <summary>Durée entre l'entrée et la sortie, sans fondu ni départ du suivant : celle d'un enchaînement choisi.</summary>
    public int PlayedMs(int lengthMs)
    {
        var (start, end) = Range(lengthMs);
        return end - start;
    }

    /// <summary>Durée de la fin sans chant. Sans repère : zéro, donc aucune superposition.</summary>
    public int OutroMs(int lengthMs)
    {
        var (start, end) = Range(lengthMs);
        return OutroStartMs is { } outro ? Math.Clamp(end - outro, 0, end - start) : 0;
    }

    /// <summary>Durée de l'intro depuis l'entrée. Sans repère : zéro.</summary>
    public int IntroMs(int lengthMs)
    {
        var (start, end) = Range(lengthMs);
        return IntroEndMs is { } intro ? Math.Clamp(intro - start, 0, end - start) : 0;
    }

    private (int Start, int End) Range(int lengthMs)
    {
        var start = CueInMs is { } cueIn && cueIn <= lengthMs ? cueIn : 0;
        var end = CueOutMs is { } cueOut && cueOut <= lengthMs ? cueOut : lengthMs;
        return end < start ? (0, lengthMs) : (start, end);
    }

    /// <summary>Ce qu'AzuraCast accepterait sans rien dire, puis ignorerait à l'antenne, est refusé ici.</summary>
    public bool IsValidFor(int lengthMs)
    {
        var (start, end) = (CueInMs ?? 0, CueOutMs ?? lengthMs);
        return start >= 0 && end <= lengthMs && start < end
            && FadeInMs is null or (>= 0 and <= MaxFadeMs)
            && FadeOutMs is null or (>= 0 and <= MaxFadeMs)
            && (FadeInMs ?? 0) + (FadeOutMs ?? 0) <= end - start
            && Within(StartNextMs) && Within(IntroEndMs) && Within(OutroStartMs)
            && (IntroEndMs ?? start) <= (OutroStartMs ?? end)
            && AiredMs(lengthMs) >= Math.Min(MinAiredMs, lengthMs);

        bool Within(int? point) => point is null || (point >= start && point <= end);
    }

    /// <summary>
    /// Gain qui amène le titre au volume visé par AutoCue, crête non prise en compte, comme lui. Nul : son trop
    /// faible pour être mesuré.
    /// </summary>
    public static double? AutoCueGain(double? lufs) => lufs is { } value ? Math.Round(AutoCueLufs - value, 1) : null;

    private const double AutoCueLufs = -14;
}
