namespace AzuraPortail.Core.Ads;

/// <summary>
/// Écran type (PUB-03) : une heure locale qui revient certains jours. Un écran sans spot n'est pas diffusé,
/// jingles compris : c'est le placement (07c) qui l'applique.
/// </summary>
public sealed class AdBreakTemplate : StationEntity
{
    public required string Name { get; set; }

    /// <summary>Jours, un bit par <see cref="DayOfWeek"/> (dimanche = 1).</summary>
    public required int Days { get; set; }

    public required TimeOnly Time { get; set; }

    /// <summary>Mode du plan de diffusion : souple ou strict.</summary>
    public required string Mode { get; set; }

    /// <summary>Retard permis pour commencer.</summary>
    public required int ToleranceMinutes { get; set; }

    /// <summary>Durée maximale, jingles compris.</summary>
    public required int MaxSeconds { get; set; }

    public required Guid OpeningJingleId { get; set; }

    public required Guid ClosingJingleId { get; set; }

    public bool IsActive { get; set; } = true;
}

/// <summary>Règle d'un secteur (PUB-05), quand la station s'écarte de la règle livrée ou la confirme.</summary>
public sealed class AdSectorRule : StationEntity
{
    public required string Sector { get; init; }

    /// <summary>Mention que le spot doit comporter. Nulle : aucune.</summary>
    public string? Mention { get; set; }

    public Guid? ConfirmedById { get; set; }

    public DateTimeOffset? ConfirmedAt { get; set; }

    public List<AdForbiddenWindow> Windows { get; } = [];
}

/// <summary>Plage interdite à un secteur, heure de la station.</summary>
public sealed class AdForbiddenWindow : Entity
{
    public Guid RuleId { get; init; }

    public required int Days { get; init; }

    public required TimeOnly Start { get; init; }

    /// <summary>Fin exclue. 00:00 : minuit, fin de journée.</summary>
    public required TimeOnly End { get; init; }
}
