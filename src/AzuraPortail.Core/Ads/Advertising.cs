namespace AzuraPortail.Core.Ads;

/// <summary>Secteur d'un annonceur, liste fermée : les règles par secteur (PUB-05) s'y accrochent.</summary>
public static class AdSector
{
    /// <summary>Tout le reste : deux annonceurs « autre » ne sont pas concurrents pour autant (ADR-43).</summary>
    public const string Other = "other";

    public static readonly IReadOnlyList<string> All =
        ["alcohol", "credit", "gambling", "automotive", "health", Other];
}

/// <summary>
/// Statuts enregistrés. « En cours » et « terminée » ne le sont pas : ils se lisent sur les dates
/// (<see cref="CampaignRules.PhaseOf"/>).
/// </summary>
public static class CampaignStatus
{
    public const string Draft = "draft";
    public const string Approved = "approved";
    public const string Paused = "paused";
    public const string Cancelled = "cancelled";

    /// <summary>Bilan figé (PUB-10) : plus rien ne change.</summary>
    public const string Closed = "closed";

    public const string Running = "running";
    public const string Ended = "ended";
}

public static class SpotStatus
{
    /// <summary>Attend une validation.</summary>
    public const string Pending = "pending";

    public const string Approved = "approved";
    public const string Rejected = "rejected";
}

public sealed class Advertiser : StationEntity
{
    public required string Name { get; set; }

    public required string Sector { get; set; }

    public string? Contact { get; set; }

    /// <summary>Identifiant dans l'outil de facturation (ADR-7).</summary>
    public string? ExternalRef { get; set; }
}

public sealed class Campaign : StationEntity
{
    public required Guid AdvertiserId { get; set; }

    public required string Name { get; set; }

    /// <summary>Premier et dernier jour de diffusion, heure de la station, bornes comprises.</summary>
    public required DateOnly StartDate { get; set; }

    public required DateOnly EndDate { get; set; }

    public required int PlannedAirings { get; set; }

    public required int Priority { get; set; }

    public string? ExternalRef { get; set; }

    public string Status { get; set; } = CampaignStatus.Draft;

    /// <summary>Augmente à chaque changement à valider : on valide ce qu'on a lu.</summary>
    public int Revision { get; set; } = 1;

    /// <summary>Qui l'a créée, et ne change plus : le commercial en tire les extraits (PUB-09).</summary>
    public required Guid CreatedById { get; init; }

    /// <summary>Dernière personne à avoir saisi le contenu : elle ne le valide pas elle-même.</summary>
    public required Guid SubmittedById { get; set; }

    public Guid? ApprovedById { get; set; }

    public DateTimeOffset? ApprovedAt { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }

    public List<CampaignWindow> Windows { get; } = [];
}

/// <summary>Jours et tranche horaire où la campagne peut passer, heure de la station.</summary>
public sealed class CampaignWindow : Entity
{
    public Guid CampaignId { get; init; }

    /// <summary>Jours, un bit par <see cref="DayOfWeek"/> (dimanche = 1).</summary>
    public required int Days { get; init; }

    public required TimeOnly Start { get; init; }

    /// <summary>Fin exclue. 00:00 : minuit, fin de journée.</summary>
    public required TimeOnly End { get; init; }

    public required int Weight { get; init; }
}

/// <summary>Une version d'un message. Son fichier et son titre sont ceux du son.</summary>
public sealed class Spot : StationEntity
{
    public required Guid CampaignId { get; init; }

    public required Guid AudioAssetId { get; init; }

    /// <summary>Part dans la rotation.</summary>
    public int Weight { get; set; } = 1;

    /// <summary>Validité en jours de la station, bornes comprises. Nul : celle de la campagne.</summary>
    public DateOnly? ValidFrom { get; set; }

    public DateOnly? ValidUntil { get; set; }

    public string Status { get; set; } = SpotStatus.Pending;

    public required Guid SubmittedById { get; set; }

    /// <summary>Version validée. Seule elle passera à l'antenne.</summary>
    public Guid? ApprovedVersionId { get; set; }

    public Guid? DecidedById { get; set; }

    public DateTimeOffset? DecidedAt { get; set; }

    public string? RejectionReason { get; set; }
}
