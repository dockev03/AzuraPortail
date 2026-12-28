using AzuraPortail.Core.Music;

namespace AzuraPortail.Core.Playout;

/// <summary>
/// Calage de la voix sur ses deux titres (VT-04), en millisecondes. Relatif à la sortie du premier titre et à la
/// fin de la voix : il ne dépend pas de l'heure de départ.
/// </summary>
/// <param name="VoiceLeadMs">Avance de la voix sur la sortie du titre précédent.</param>
/// <param name="NextLeadMs">Avance du titre suivant sur la fin de la voix.</param>
/// <param name="MusicDuckDb">Baisse de la musique sous la voix.</param>
public sealed record VoiceMix(int VoiceLeadMs, int NextLeadMs, int MusicDuckDb)
{
    public const int MinDuckDb = -24;
    public const int DefaultDuckDb = -12;

    /// <summary>
    /// Calage d'après les repères, comme celui que propose l'écran : la voix part à la fin de la partie chantée et
    /// l'intro du titre suivant finit avec elle.
    /// </summary>
    public static VoiceMix FromCues(
        CuePoints previous, int previousLengthMs, CuePoints next, int nextLengthMs, int voiceMs,
        int duckDb = DefaultDuckDb)
    {
        var lead = previous.OutroMs(previousLengthMs);
        return new(lead, Math.Min(next.IntroMs(nextLengthMs), Math.Max(voiceMs - lead, 0)), duckDb);
    }

    /// <param name="previousMs">Durée jouée du titre précédent, entre son entrée et sa sortie.</param>
    /// <param name="nextMs">Durée jouée du titre suivant.</param>
    public bool IsValidFor(int previousMs, int voiceMs, int nextMs) =>
        VoiceLeadMs >= 0 && VoiceLeadMs <= previousMs
        && NextLeadMs >= 0 && NextLeadMs <= nextMs
        // Les deux titres ne se chevauchent jamais : le suivant part au plus tôt à la sortie du précédent.
        && NextLeadMs <= Math.Max(0, voiceMs - VoiceLeadMs)
        && MusicDuckDb is >= MinDuckDb and <= 0;
}
