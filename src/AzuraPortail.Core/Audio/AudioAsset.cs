namespace AzuraPortail.Core.Audio;

public static class AudioKind
{
    public const string Segment = "segment";
    public const string Spot = "spot";
    public const string Jingle = "jingle";
    public const string Music = "music";
    public const string Fallback = "fallback";

    /// <summary>Partie d'une émission enregistrée (PAD-01). Sans émission sur le son : ses droits sont ceux de la partie.</summary>
    public const string Recorded = "recorded";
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

    /// <summary>Corrigée par le portail à partir de la version envoyée (CHR-06).</summary>
    public const string Correction = "correction";
}

/// <summary>Un son, tel qu'on le désigne. Ses fichiers sont des <see cref="AudioVersion"/>.</summary>
public sealed class AudioAsset : StationEntity
{
    /// <summary>La personne qui l'a déposé. Nul : reçu d'un appareil, <see cref="DeviceId"/>.</summary>
    public Guid? OwnerId { get; init; }

    /// <summary>L'appareil du studio qui l'a envoyé (PAD-03).</summary>
    public Guid? DeviceId { get; init; }

    /// <summary>Émission ou chronique, qui porte les droits. Nul pour les sons de station.</summary>
    public Guid? ShowId { get; init; }

    public required string Kind { get; init; }

    public required string Title { get; set; }

    public string Status { get; set; } = AudioStatus.Processing;

    /// <summary>Fin de validité : passé cet instant, le son ne part plus (CHR-04). Nul : jamais.</summary>
    public DateTimeOffset? ExpiresAt { get; set; }

    public string? Rejection { get; set; }

    /// <summary><see cref="AudioEditStatus"/> de la dernière découpe demandée. Nul : rien en cours.</summary>
    public string? EditStatus { get; set; }

    public int? DurationMs { get; set; }

    /// <summary>
    /// Version retenue pour l'antenne. Nulle tant que le son n'est pas vérifié. Durée, empreinte et volume sont les siens.
    /// </summary>
    public Guid? CurrentVersionId { get; private set; }

    /// <summary>Empreinte du fichier de la version retenue.</summary>
    public string? Sha256 { get; set; }

    /// <summary>Volume intégré. Nul pour un son muet ou trop court.</summary>
    public double? Lufs { get; set; }

    /// <summary>Crête vraie, en dBTP.</summary>
    public double? PeakDb { get; set; }

    public List<AudioVersion> Versions { get; } = [];

    public void Retain(AudioVersion version)
    {
        CurrentVersionId = version.Id;
        version.WasRetained = true;
        DurationMs = version.DurationMs;
        Sha256 = version.Sha256;
        Lufs = version.Lufs;
        PeakDb = version.PeakDb;
    }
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

    /// <summary>Change une fois pour une prise, à sa conversion en FLAC.</summary>
    public required long SizeBytes { get; set; }

    /// <summary>Format établi par le décodage.</summary>
    public string? Format { get; set; }

    public int? DurationMs { get; set; }

    public string? Sha256 { get; set; }

    /// <summary>Forme d'onde : une crête par tranche, de 0 à 255.</summary>
    public byte[]? Peaks { get; set; }

    /// <summary>Volume intégré. Nul pour un son muet ou trop court.</summary>
    public double? Lufs { get; set; }

    /// <summary>Crête vraie, en dBTP.</summary>
    public double? PeakDb { get; set; }

    public int? LeadingSilenceMs { get; set; }

    public int? TrailingSilenceMs { get; set; }

    /// <summary>Saturation : une correction en hérite, elle ne la répare pas.</summary>
    public bool IsClipped { get; set; }

    /// <summary><see cref="AudioChannel"/> sans son, l'autre en ayant.</summary>
    public string? SilentChannel { get; set; }

    /// <summary>Cible de la station au moment de la mesure. Nulle : jamais mesurée.</summary>
    public double? TargetLufs { get; set; }

    /// <summary>
    /// Retenue au moins une fois : elle a pu être validée ou envoyée, donc elle ne s'efface plus. Tenu à jour pour
    /// les découpes seulement ; les versions d'avant 09b restent à faux.
    /// </summary>
    public bool WasRetained { get; set; }

    /// <summary><see cref="AudioEdit"/> en JSON, pour une découpe.</summary>
    public string? Edits { get; set; }

    /// <summary>Tâche de montage qui l'a produite. Elle n'est proposée au choix qu'une fois acceptée.</summary>
    public Guid? MontageTaskId { get; init; }

    /// <summary>Rendue par le monteur : elle ne s'efface plus, ses commentaires la visent.</summary>
    public DateTimeOffset? DeliveredAt { get; set; }

    /// <summary>Identifiant unique AzuraCast, une fois ce fichier envoyé.</summary>
    public string? AzuracastMediaId { get; set; }

    public void Apply(AudioMeasure measure, double targetLufs)
    {
        DurationMs = measure.DurationMs;
        Peaks = measure.Peaks;
        Lufs = measure.Lufs;
        PeakDb = measure.PeakDb;
        LeadingSilenceMs = measure.LeadingSilenceMs;
        TrailingSilenceMs = measure.TrailingSilenceMs;
        IsClipped = measure.IsClipped;
        SilentChannel = measure.SilentChannel;
        TargetLufs = targetLufs;
    }

    /// <summary>Les mesures enregistrées. Nul tant que la version n'est pas mesurée.</summary>
    public AudioMeasure? Measure() =>
        TargetLufs is null
            ? null
            : new(Lufs, PeakDb, DurationMs!.Value, LeadingSilenceMs!.Value, TrailingSilenceMs!.Value, IsClipped,
                SilentChannel, Peaks!);
}

/// <summary>Envoi en cours, gardé pour reprendre après une coupure.</summary>
public sealed class AudioUpload : StationEntity
{
    /// <summary>La personne qui envoie. Nul : un appareil, <see cref="DeviceId"/>.</summary>
    public Guid? OwnerId { get; init; }

    /// <summary>L'appareil du studio qui envoie (PAD-03). Réassocié, il reprend l'envoi sous son nouvel identifiant.</summary>
    public Guid? DeviceId { get; set; }

    /// <summary>Émission d'un son de chronique. Nul pour un spot.</summary>
    public Guid? ShowId { get; init; }

    /// <summary>Campagne d'un spot. Nul pour un son d'émission.</summary>
    public Guid? CampaignId { get; init; }

    /// <summary>Jingle de station : ni émission ni campagne.</summary>
    public bool IsJingle { get; init; }

    /// <summary>Prise faite dans le navigateur (CHR-07) : WebM et MP4 admis, convertis avant l'analyse.</summary>
    public bool IsRecording { get; init; }

    /// <summary>Rendu d'un montage (CHR-09) : ni émission, ni campagne, ni jingle.</summary>
    public Guid? MontageTaskId { get; init; }

    /// <summary>Partie d'une émission enregistrée (PAD-01).</summary>
    public Guid? RecordingPartId { get; init; }

    public required string FileName { get; set; }

    public required long SizeBytes { get; init; }

    /// <summary>
    /// Reconnaît le même fichier à la reprise : SHA-256 du premier morceau, ou du fichier entier pour un appareil.
    /// </summary>
    public required string Fingerprint { get; init; }

    public long ReceivedBytes { get; set; }
}
