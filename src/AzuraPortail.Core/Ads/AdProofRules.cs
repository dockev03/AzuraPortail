using AzuraPortail.Core.Archive;

namespace AzuraPortail.Core.Ads;

/// <summary>Trou de l'archive, réduit à ce qui dit si l'enregistreur écoutait.</summary>
public readonly record struct RecorderGap(DateTimeOffset Start, DateTimeOffset? End, string Cause);

/// <summary>Relevé du nombre de connectés.</summary>
public readonly record struct ListenerReading(
    DateTimeOffset At, int Listeners, bool IsLive, bool? IsRecorderListening = null);

/// <summary>Règles du justificatif (PUB-09, ADR-49).</summary>
public static class AdProofRules
{
    /// <summary>Un relevé plus éloigné du passage ne dit rien de lui.</summary>
    public static readonly TimeSpan SampleReach = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Auditeurs connectés au moment du passage, ou nul si on ne le sait pas. L'enregistreur de l'archive compte
    /// comme un auditeur dans AzuraCast : il est retiré, sauf preuve qu'il n'écoutait pas.
    /// </summary>
    public static int? Listeners(int? counted, bool isRecorderListening) =>
        counted is not { } total ? null
        : !isRecorderListening ? total
        // Connecté mais compté nulle part : le comptage d'AzuraCast ne fonctionne pas.
        : total > 0 ? total - 1
        : null;

    /// <summary>Relevé le plus proche du milieu du passage, nul s'ils sont tous trop loin.</summary>
    public static ListenerReading? Nearest(
        IEnumerable<ListenerReading> readings, DateTimeOffset start, DateTimeOffset end)
    {
        var middle = start + ((end - start) / 2);
        return readings
            .Where(r => r.At >= start - SampleReach && r.At <= end + SampleReach)
            .OrderBy(r => (r.At - middle).Duration()).ThenBy(r => r.At)
            .Select(r => (ListenerReading?)r)
            .FirstOrDefault();
    }

    /// <summary>
    /// Faux seulement si un trou sans connexion couvre tout le passage. Dans le doute, l'enregistreur écoutait :
    /// mieux vaut un auditeur de moins qu'un de trop. Un repli d'Icecast et un disque plein gardent la connexion.
    /// </summary>
    public static bool IsRecorderListening(
        IEnumerable<RecorderGap> gaps, DateTimeOffset start, DateTimeOffset end) =>
        !gaps.Any(gap => gap.Cause is not (ArchiveGapCause.Fallback or ArchiveGapCause.Disk)
            && gap.Start <= start && (gap.End is null || gap.End >= end));
}
