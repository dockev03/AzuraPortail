using AzuraPortail.Core.Audio;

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

    public LoudnessTarget Loudness => new(TargetLufs, TargetPeakDb);
}
