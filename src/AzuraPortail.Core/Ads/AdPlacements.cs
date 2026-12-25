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

    /// <summary>Élément du plan de diffusion, gardé même annulé : une preuve tardive peut encore arriver.</summary>
    public Guid? PlayoutItemId { get; set; }

    /// <summary>Parti à l'antenne avant un changement : son contenu ne bouge plus.</summary>
    public DateTimeOffset? LockedAt { get; set; }

    /// <summary>Jugement de l'élément du plan déjà reporté sur les spots.</summary>
    public DateTimeOffset? SettledAt { get; set; }

    public List<AdPlacement> Placements { get; } = [];
}

public static class AdPlacementStatus
{
    /// <summary>Prévu, ou passé sans preuve pour l'instant.</summary>
    public const string Planned = "planned";

    /// <summary>Retiré d'un écran déjà gelé, sans remplaçant.</summary>
    public const string Cancelled = "cancelled";

    /// <summary>Prouvé, assez long pour compter (<see cref="AdAiring.Counts"/>).</summary>
    public const string Aired = "aired";

    /// <summary>Pas de preuve une fois le journal complet, ou passage trop court : à replacer.</summary>
    public const string Missed = "missed";

    /// <summary>Manqué, puis rattrapé : son remplaçant est prouvé (PUB-08).</summary>
    public const string MadeGood = "made_good";

    /// <summary>Retiré à la main : l'automate ne remet pas la campagne dans cet écran.</summary>
    public const string Excluded = "excluded";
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

    /// <summary>Fichier exact placé : la version validée à ce moment-là.</summary>
    public Guid? AudioVersionId { get; set; }

    /// <summary>Durée prouvée par le journal. Nulle tant que rien n'est jugé.</summary>
    public int? PlayedMs { get; set; }

    /// <summary>Passage manqué que celui-ci rattrape. Toujours l'original, même si un premier rattrapage a échoué.</summary>
    public Guid? MakesGoodId { get; set; }

    /// <summary>Alerte « manqué sans rattrapage possible » envoyée.</summary>
    public DateTimeOffset? AlertedAt { get; set; }

    public string Status { get; set; } = AdPlacementStatus.Planned;

    /// <summary>
    /// Placé à la main : l'automate ne le déplace jamais, il ne peut que le retirer. Le premier saisi passe avant les
    /// suivants. Nul : placé par l'automate. Qui l'a fait est au journal d'audit.
    /// </summary>
    public DateTimeOffset? ManualAt { get; set; }
}

/// <summary>Passages sans place d'une campagne au dernier calcul, et pourquoi. Pas de ligne : tout est placé.</summary>
public sealed class AdShortfall : StationEntity
{
    public required Guid CampaignId { get; init; }

    public required int Missing { get; set; }

    /// <summary>Objet JSON : nombre d'écrans par <see cref="PlacementReason"/>.</summary>
    public required string Reasons { get; set; }
}
