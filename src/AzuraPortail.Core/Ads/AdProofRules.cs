using AzuraPortail.Core.Archive;
using AzuraPortail.Core.Plays;

namespace AzuraPortail.Core.Ads;

/// <summary>Trou de l'archive, réduit à ce qui dit si l'enregistreur écoutait.</summary>
public readonly record struct RecorderGap(DateTimeOffset Start, DateTimeOffset? End, string Cause);

/// <summary>Règles du justificatif (PUB-09, ADR-49).</summary>
public static class AdProofRules
{
    /// <summary>
    /// Auditeurs connectés au moment du passage, ou nul si on ne le sait pas. L'enregistreur de l'archive compte
    /// comme un auditeur dans AzuraCast : il est retiré, sauf preuve qu'il n'écoutait pas. Le studio n'envoie rien.
    /// </summary>
    public static int? Listeners(string origin, int? counted, bool isRecorderListening) =>
        origin != PlayOrigin.H24 || counted is not { } total ? null
        : !isRecorderListening ? total
        // Connecté mais compté nulle part : le comptage d'AzuraCast ne fonctionne pas.
        : total > 0 ? total - 1
        : null;

    /// <summary>
    /// Faux seulement si un trou sans connexion couvre tout le passage. Dans le doute, l'enregistreur écoutait :
    /// mieux vaut un auditeur de moins qu'un de trop. Un repli d'Icecast garde la connexion.
    /// </summary>
    public static bool IsRecorderListening(
        IEnumerable<RecorderGap> gaps, DateTimeOffset start, DateTimeOffset end) =>
        !gaps.Any(gap => gap.Cause != ArchiveGapCause.Fallback
            && gap.Start <= start && (gap.End is null || gap.End >= end));
}
