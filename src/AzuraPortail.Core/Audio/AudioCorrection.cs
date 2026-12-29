namespace AzuraPortail.Core.Audio;

public static class AudioChannel
{
    public const string Left = "left";
    public const string Right = "right";
}

/// <summary>Points à signaler sur un son, sans jamais bloquer. Codes stables, traduits côté web.</summary>
public static class AudioWarning
{
    public const string Silent = "silent";
    public const string Clipped = "clipped";
    public const string SilentChannel = "silent_channel";
    public const string OffTarget = "off_target";
    public const string Duration = "duration";
}

/// <summary>Ce que le décodage complet d'un fichier établit.</summary>
public sealed record AudioMeasure(
    double? Lufs,
    double? PeakDb,
    int DurationMs,
    int LeadingSilenceMs,
    int TrailingSilenceMs,
    bool IsClipped,
    string? SilentChannel,
    byte[] Peaks);

/// <summary>Volume visé par la station : LUFS intégrés et crête vraie en dBTP.</summary>
public readonly record struct LoudnessTarget(double Lufs, double PeakDb)
{
    public const double DefaultLufs = -16;
    public const double DefaultPeakDb = -1;

    public bool IsValid => Lufs is >= -30 and <= -10 && PeakDb is >= -6 and <= 0;
}

/// <summary>
/// Correction proposée d'office : blancs, canal muet, volume. Un gain constant, et un limiteur seulement si une crête
/// dépasse. La saturation est signalée, jamais réparée.
/// </summary>
public sealed record AudioCorrection(int StartMs, int EndMs, string? SilentChannel, double GainDb, bool Limit)
{
    /// <summary>Seuil des blancs, le même que celui d'AntennaLive.</summary>
    public const double SilenceDb = -50;

    /// <summary>Blanc gardé au début et à la fin.</summary>
    public const int KeptSilenceMs = 200;

    /// <summary>Au-delà, un son presque muet ne donnerait que du souffle.</summary>
    public const double MaxGainDb = 20;

    /// <summary>Travail demandé au limiteur, au plus : au-delà il s'entend.</summary>
    public const double MaxReductionDb = 6;

    /// <summary>Écart de volume qu'on ne corrige pas.</summary>
    public const double ToleranceDb = 0.5;

    /// <summary>Écart de volume signalé après correction.</summary>
    public const double WarningDb = 1;

    private const double DurationTolerance = 0.1;

    /// <summary>Un seul canal copié sur les deux : deux fois plus d'énergie.</summary>
    private const double DoubledChannelDb = 3.01;

    /// <summary>Nul : rien à corriger, ou rien à entendre.</summary>
    public static AudioCorrection? For(AudioMeasure measure, LoudnessTarget target)
    {
        if (measure is not { Lufs: { } lufs, PeakDb: { } peak })
        {
            return null;
        }

        var start = TrimOf(measure.LeadingSilenceMs);
        var end = measure.DurationMs - TrimOf(measure.TrailingSilenceMs);
        var gap = target.Lufs - lufs - (measure.SilentChannel is null ? 0 : DoubledChannelDb);
        var gain = Capped(Math.Abs(gap) <= ToleranceDb ? 0 : gap, peak, target);
        var limit = peak + gain > target.PeakDb;
        return start == 0 && end == measure.DurationMs && measure.SilentChannel is null && gain == 0 && !limit
            ? null
            : new(start, end, measure.SilentChannel, gain, limit);
    }

    /// <summary>Blanc retiré. Un blanc à peine plus long que ce qu'on garde ne vaut pas une coupe.</summary>
    public static int TrimOf(int silenceMs) => silenceMs > KeptSilenceMs + 100 ? silenceMs - KeptSilenceMs : 0;

    /// <summary>Le limiteur baisse aussi un peu le volume : gain à reprendre au second rendu.</summary>
    public AudioCorrection Adjusted(AudioMeasure original, AudioMeasure rendered, LoudnessTarget target)
    {
        var missing = target.Lufs - (rendered.Lufs ?? target.Lufs);
        return Math.Abs(missing) <= ToleranceDb || original.PeakDb is not { } peak
            ? this
            : this with { GainDb = Capped(GainDb + missing, peak, target) };
    }

    /// <summary>Points à signaler sur la version retenue. Rien tant qu'elle n'est pas mesurée.</summary>
    public static IReadOnlyList<string> Warnings(AudioVersion version, int? expectedSeconds)
    {
        if (version.TargetLufs is not { } target)
        {
            return [];
        }

        var warnings = new List<string>();
        if (version.Lufs is not { } lufs)
        {
            warnings.Add(AudioWarning.Silent);
        }
        else if (Math.Abs(lufs - target) > WarningDb)
        {
            warnings.Add(AudioWarning.OffTarget);
        }

        if (version.IsClipped)
        {
            warnings.Add(AudioWarning.Clipped);
        }

        if (version.SilentChannel is not null)
        {
            warnings.Add(AudioWarning.SilentChannel);
        }

        if (expectedSeconds is { } seconds && version.DurationMs is { } duration
            && Math.Abs(duration - (seconds * 1000.0)) > seconds * 1000.0 * DurationTolerance)
        {
            warnings.Add(AudioWarning.Duration);
        }

        return warnings;
    }

    private static double Capped(double gain, double peak, LoudnessTarget target) =>
        Math.Min(Math.Min(gain, MaxGainDb), target.PeakDb + MaxReductionDb - peak);
}
