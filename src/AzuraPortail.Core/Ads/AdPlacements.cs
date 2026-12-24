namespace AzuraPortail.Core.Ads;

/// <summary>
/// Occurrence d'un écran type à une date (PUB-04). Elle copie ce qu'elle doit à l'écran type : le modifier ne
/// réécrit pas le passé.
/// </summary>
public sealed class AdBreak : StationEntity
{
    public required Guid TemplateId { get; init; }

    /// <summary>Date prévue à la station, même si un changement d'heure décale l'écran.</summary>
    public required DateOnly Date { get; init; }

    public required string Name { get; set; }

    public required DateTimeOffset DueAt { get; set; }

    /// <summary>Dernier instant pour commencer.</summary>
    public required DateTimeOffset WindowEnd { get; set; }

    public required string Mode { get; set; }

    /// <summary>Durée maximale, jingles compris.</summary>
    public required int MaxSeconds { get; set; }

    public required Guid OpeningJingleId { get; set; }

    public required Guid ClosingJingleId { get; set; }

    /// <summary>Pourquoi l'écran ne peut rien recevoir, voir <see cref="PlacementReason"/>. Nul : utilisable.</summary>
    public string? Issue { get; set; }

    public List<AdPlacement> Placements { get; } = [];
}

public static class AdPlacementStatus
{
    /// <summary>Prévu. Ne dit jamais que le spot est passé : la preuve vient avec 07d.</summary>
    public const string Planned = "planned";

    /// <summary>Retiré d'un écran déjà gelé, sans remplaçant.</summary>
    public const string Cancelled = "cancelled";
}

/// <summary>Un spot dans un écran.</summary>
public sealed class AdPlacement : Entity
{
    public Guid AdBreakId { get; init; }

    /// <summary>Ordre dans l'écran, à partir de 0. Un retrait laisse un trou.</summary>
    public required int Position { get; set; }

    public required Guid CampaignId { get; init; }

    public required Guid SpotId { get; set; }

    /// <summary>Durée de la version validée au moment du placement.</summary>
    public required int DurationMs { get; set; }

    public string Status { get; set; } = AdPlacementStatus.Planned;
}

/// <summary>Passages sans place d'une campagne au dernier calcul, et pourquoi. Pas de ligne : tout est placé.</summary>
public sealed class AdShortfall : StationEntity
{
    public required Guid CampaignId { get; init; }

    public required int Missing { get; set; }

    /// <summary>Objet JSON : nombre d'écrans par <see cref="PlacementReason"/>.</summary>
    public required string Reasons { get; set; }
}
