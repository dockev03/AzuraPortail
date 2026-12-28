using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Archive;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Segments;
using AzuraPortail.Core.Setup;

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

    /// <summary>Part d'un spot à diffuser pour que le passage compte, en pour cent (PUB-08).</summary>
    public int AdMinAiredPercent { get; set; } = AdAiring.DefaultMinPercent;

    /// <summary>Durée de conservation de l'archive d'antenne, en jours (PIL-04).</summary>
    public int ArchiveRetentionDays { get; set; } = ArchiveRules.DefaultRetentionDays;

    /// <summary>Étapes validées de l'assistant de première configuration (INS-05).</summary>
    public SetupStep SetupDone { get; set; }

    /// <summary>L'admin ne veut plus du rappel sur l'accueil.</summary>
    public bool SetupDismissed { get; set; }

    public LoudnessTarget Loudness => new(TargetLufs, TargetPeakDb);
}
