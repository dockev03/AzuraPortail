namespace AzuraPortail.Core.Audio;

public static class AudioKind
{
    public const string Segment = "segment";
    public const string Spot = "spot";
    public const string Jingle = "jingle";
    public const string Music = "music";
    public const string Fallback = "fallback";
}

public static class AudioStatus
{
    /// <summary>Reçu en entier, pas encore vérifié.</summary>
    public const string Processing = "processing";

    public const string Ready = "ready";

    /// <summary>Refusé : voir <see cref="AudioAsset.Rejection"/>. Le fichier est effacé.</summary>
    public const string Rejected = "rejected";
}

/// <summary>Motifs de refus stables, traduits côté web.</summary>
public static class AudioRejection
{
    public const string NotAudio = "not_audio";
    public const string TooLong = "too_long";
    public const string AnalysisFailed = "analysis_failed";
}

public static class AudioOrigin
{
    public const string Upload = "upload";
    public const string Recording = "recording";
    public const string Edit = "edit";
    public const string Montage = "montage";
}

/// <summary>Un son, tel qu'on le désigne. Ses fichiers sont des <see cref="AudioVersion"/>.</summary>
public sealed class AudioAsset : StationEntity
{
    public required Guid OwnerId { get; init; }

    /// <summary>Émission ou chronique, qui porte les droits. Nul pour les sons de station.</summary>
    public Guid? ShowId { get; init; }

    public required string Kind { get; init; }

    public required string Title { get; set; }

    public string Status { get; set; } = AudioStatus.Processing;

    public string? Rejection { get; set; }

    public int? DurationMs { get; set; }

    /// <summary>Empreinte du fichier de la version courante.</summary>
    public string? Sha256 { get; set; }

    /// <summary>Volume intégré, mesuré à l'étape 04b.</summary>
    public double? Lufs { get; set; }

    /// <summary>Crête, mesurée à l'étape 04b.</summary>
    public double? PeakDb { get; set; }

    /// <summary>Identifiant unique AzuraCast, une fois le son envoyé.</summary>
    public string? AzuracastMediaId { get; set; }

    public List<AudioVersion> Versions { get; } = [];
}

/// <summary>Un fichier d'un son. L'original n'est jamais modifié.</summary>
public sealed class AudioVersion : Entity
{
    public Guid AssetId { get; init; }

    public required int Number { get; init; }

    public required string Origin { get; init; }

    /// <summary>Nom du fichier dans le stockage : un UUID, jamais le nom envoyé.</summary>
    public required Guid FileId { get; init; }

    /// <summary>Nom d'origine, gardé en base seulement.</summary>
    public required string OriginalName { get; init; }

    public required long SizeBytes { get; init; }

    /// <summary>Format établi par le décodage.</summary>
    public string? Format { get; set; }

    public int? DurationMs { get; set; }

    public string? Sha256 { get; set; }

    /// <summary>Forme d'onde : une crête par tranche, de 0 à 255.</summary>
    public byte[]? Peaks { get; set; }

    /// <summary>Points de coupe et fondus en JSON, à partir de l'étape 09b.</summary>
    public string? Edits { get; set; }
}

/// <summary>Envoi en cours, gardé pour reprendre après une coupure.</summary>
public sealed class AudioUpload : StationEntity
{
    public required Guid OwnerId { get; init; }

    public required Guid ShowId { get; init; }

    public required string FileName { get; set; }

    public required long SizeBytes { get; init; }

    /// <summary>SHA-256 du premier morceau : reconnaît le même fichier à la reprise.</summary>
    public required string Fingerprint { get; init; }

    public long ReceivedBytes { get; set; }
}
