using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Segments;

namespace AzuraPortail.Core;

/// <summary>La station. Une seule ligne en V1 (ADR-9), aucune valeur en dur.</summary>
public sealed class Station : Entity
{
    public required string Name { get; set; }

    public string? Slogan { get; set; }

    /// <summary>Identifiant IANA du fuseau de la station.</summary>
    public required string TimeZone { get; set; }

    public required string Language { get; set; }

    /// <summary>Réglages du thème en JSON. Nul : couleurs d'origine.</summary>
    public string? Theme { get; set; }

    /// <summary>Volume visé, à aligner avec le traitement d'AzuraCast (INTEGRATIONS.md).</summary>
    public double TargetLufs { get; set; } = LoudnessTarget.DefaultLufs;

    /// <summary>Crête vraie à ne pas dépasser, en dBTP.</summary>
    public double TargetPeakDb { get; set; } = LoudnessTarget.DefaultPeakDb;

    /// <summary>Délai, avant un rendez-vous encore vide, de la première alerte (CHR-05).</summary>
    public int EmptySlotAlertMinutes { get; set; } = SegmentRules.DefaultAlertMinutes;

    public LoudnessTarget Loudness => new(TargetLufs, TargetPeakDb);
}
