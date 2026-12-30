using AzuraPortail.Core.Audio;

namespace AzuraPortail.Core.Recordings;

/// <summary>État d'une émission, lu sur ses parties. Codes du contrat studio (18c).</summary>
public static class RecordingStatus
{
    /// <summary>Aucune partie, ou un fichier manque.</summary>
    public const string Uploading = "uploading";

    public const string Analyzing = "analyzing";

    public const string Rejected = "rejected";

    public const string Ready = "ready";
}

/// <summary>Points signalés avant la diffusion, sans jamais bloquer.</summary>
public static class RecordingProblem
{
    public const string TooLong = "too_long_for_slot";

    public const string TooShort = "too_short_for_slot";

    /// <summary>Un écran ou une chronique n'a pas de coupure assez proche : il ne passera pas pendant l'émission.</summary>
    public const string ScreenUnplaced = "screen_unplaced";

    /// <summary>Le créneau sera fini avant une partie : elle ne passera pas.</summary>
    public const string PartsCut = "parts_cut";

    /// <summary>La grille ne porte plus ce créneau pour cette émission.</summary>
    public const string SlotGone = "slot_gone";
}

public static class RecordingRules
{
    public const int MaxParts = 20;

    public const int MaxTracks = 200;

    public const int MaxTitleLength = 200;

    /// <summary>Passé ce délai avant le début du créneau, plus aucun changement.</summary>
    public static readonly TimeSpan FreezeLead = TimeSpan.FromHours(1);

    /// <summary>Alerte aux auteurs sans émission prête.</summary>
    public static readonly TimeSpan AuthorAlertLead = TimeSpan.FromHours(24);

    /// <summary>Alerte aux responsables : deux heures avant le gel.</summary>
    public static readonly TimeSpan ManagerAlertLead = TimeSpan.FromHours(3);

    /// <summary>Vide au-delà duquel une émission trop courte est signalée.</summary>
    private const double ShortTolerance = 0.1;

    public static DateTimeOffset FrozenAt(DateTimeOffset start) => start - FreezeLead;

    public static bool IsFrozen(DateTimeOffset start, DateTimeOffset now) => now >= FrozenAt(start);

    /// <summary>Qui prévenir maintenant. Rien une fois le créneau commencé.</summary>
    public static (bool Authors, bool Managers) AlertsDue(DateTimeOffset start, DateTimeOffset now) =>
        now >= start ? (false, false)
            : (now >= start - AuthorAlertLead, now >= start - ManagerAlertLead);

    /// <param name="parts">Un élément par partie : l'état de son fichier, nul s'il n'est pas arrivé.</param>
    public static string Status(IReadOnlyList<string?> parts) =>
        parts.Contains(AudioStatus.Rejected) ? RecordingStatus.Rejected
            : parts.Count == 0 || parts.Contains(null) ? RecordingStatus.Uploading
            : parts.Any(p => p != AudioStatus.Ready) ? RecordingStatus.Analyzing
            : RecordingStatus.Ready;

    /// <summary>Écart entre les parties, écrans pub compris, et le créneau.</summary>
    public static string? Duration(long partsMs, long screensMs, TimeSpan slot)
    {
        var total = TimeSpan.FromMilliseconds(partsMs + screensMs);
        return total > slot ? RecordingProblem.TooLong
            : total < slot * (1 - ShortTolerance) ? RecordingProblem.TooShort
            : null;
    }

    /// <summary>
    /// Ce que la correction a retiré au début du fichier : les heures des titres sont gardées sur l'original et
    /// affichées sur la version retenue.
    /// </summary>
    public static int TrimmedStartMs(string retainedOrigin, int? originalLeadingSilenceMs) =>
        retainedOrigin == AudioOrigin.Correction && originalLeadingSilenceMs is { } silence
            ? AudioCorrection.TrimOf(silence)
            : 0;
}
