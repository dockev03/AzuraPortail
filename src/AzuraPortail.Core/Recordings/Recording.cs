namespace AzuraPortail.Core.Recordings;

/// <summary>Une émission enregistrée au studio, déposée pour un créneau « enregistré » de la grille (PAD-01).</summary>
public sealed class Recording : StationEntity
{
    public required Guid ShowId { get; init; }

    /// <summary>Date locale du créneau.</summary>
    public required DateOnly Date { get; init; }

    /// <summary>Clé du créneau dans la grille. Pour une exception qui le remplace, celle du créneau remplacé.</summary>
    public required Guid BlockKey { get; init; }

    public required string Title { get; set; }

    /// <summary>Début et durée du créneau au dépôt : ils restent affichés s'il quitte la grille.</summary>
    public required DateTimeOffset StartsAt { get; set; }

    public required int DurationMinutes { get; set; }

    /// <summary>Dernier état donné par AzuraCast, voir <see cref="Music.PreparedAirState"/>.</summary>
    public string? AirState { get; set; }

    /// <summary>Pourquoi elle n'est pas envoyée à l'antenne, voir <see cref="RecordingHold"/>.</summary>
    public string? Hold { get; set; }

    /// <summary>Au gel : ce qui risque de ne pas passer a été annoncé.</summary>
    public DateTimeOffset? WarnedAt { get; set; }

    /// <summary>Arrêt ou diffusion incomplète déjà annoncés.</summary>
    public DateTimeOffset? AlertedAt { get; set; }

    /// <summary>Reçue du studio (PAD-03) : empreinte de sa dernière déclaration. Nulle : déposée dans le portail.</summary>
    public string? DeclaredHash { get; set; }

    public List<RecordingPart> Parts { get; } = [];
}

/// <summary>Une partie de l'émission. Sans son : son fichier n'est pas encore arrivé.</summary>
public sealed class RecordingPart : StationEntity
{
    public required Guid RecordingId { get; init; }

    public required int Position { get; set; }

    public Guid? AudioAssetId { get; set; }

    /// <summary>Une coupure pub suit cette partie.</summary>
    public bool AdBreakAfter { get; set; }

    /// <summary>Fichier annoncé par le studio (PAD-03). Nul : partie ajoutée dans le portail.</summary>
    public string? DeclaredSha256 { get; set; }

    public long? DeclaredSize { get; set; }

    public string? DeclaredName { get; set; }

    public List<RecordingTrack> Tracks { get; } = [];
}

/// <summary>Un titre entendu dans une partie.</summary>
public sealed class RecordingTrack : Entity
{
    public Guid PartId { get; init; }

    /// <summary>Depuis le début du fichier envoyé, avant toute correction.</summary>
    public required int OffsetMs { get; init; }

    public required string Title { get; init; }

    public string? Artist { get; init; }

    /// <summary>Durée entendue, mesurée par le studio. Nulle : inconnue.</summary>
    public int? DurationMs { get; init; }

    public string? Isrc { get; init; }
}

/// <summary>Alertes déjà parties pour une date d'un créneau « enregistré » (PAD-02).</summary>
public sealed class RecordingAlert : StationEntity
{
    public required Guid ShowId { get; init; }

    public required DateTimeOffset StartsAt { get; init; }

    public DateTimeOffset? AuthorAlertedAt { get; set; }

    public DateTimeOffset? ManagerAlertedAt { get; set; }
}
