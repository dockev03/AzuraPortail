
namespace AzuraPortail.Core.Ads;

/// <summary>Un passage tel qu'il est figé à la clôture, ou apporté par un ajustement (PUB-10).</summary>
/// <param name="Id">Identifiant du passage, stable.</param>
/// <param name="At">Début prouvé à l'heure de la station. Nul : non disponible.</param>
/// <param name="Mode">« h24 », « live », ou nul si on ne le sait plus.</param>
/// <param name="Listeners">Connectés au moment du passage, pas une audience mesurée. Nul : non disponible.</param>
/// <param name="OnStream">Faux : rien sur le flux ne permet d'en tirer un extrait.</param>
public sealed record ClosedAiring(
    Guid Id,
    DateTimeOffset? At,
    DateTimeOffset? EndedAt,
    int DurationMs,
    string Spot,
    string? Mode,
    int? Listeners,
    bool OnStream);

public sealed record ClosedCampaign(
    Guid Id,
    string Name,
    string? ExternalRef,
    DateOnly StartDate,
    DateOnly EndDate,
    int PlannedAirings,
    bool IsCancelled);

public sealed record ClosedAdvertiser(Guid Id, string Name, string? ExternalRef);

/// <summary>Bilan figé. Jamais de prix, de TVA ni de facture (ADR-7).</summary>
/// <param name="MissedIds">Passages manqués et non rattrapés à la clôture.</param>
/// <param name="MadeGoodIds">Passages manqués puis rattrapés à la clôture.</param>
public sealed record ClosureContent(
    string Station,
    string? Slogan,
    string TimeZone,
    ClosedCampaign Campaign,
    ClosedAdvertiser Advertiser,
    IReadOnlyList<ClosedAiring> Airings,
    IReadOnlyList<Guid> MissedIds,
    IReadOnlyList<Guid> MadeGoodIds);

/// <summary>Clôture d'une campagne. Son identifiant est celui que l'outil de facturation retient.</summary>
public sealed class CampaignClosure : StationEntity
{
    public required Guid CampaignId { get; init; }

    public required DateTimeOffset ClosedAt { get; init; }

    public required Guid ClosedById { get; init; }

    /// <summary>JSON de <see cref="ClosureContent"/>. La base refuse de le modifier.</summary>
    public required string Content { get; init; }
}

public static class AdjustmentKind
{
    /// <summary>Preuve arrivée après la clôture, ajoutée par le portail.</summary>
    public const string LateProof = "late_proof";

    /// <summary>Passage retiré à la main, avec son motif.</summary>
    public const string Withdrawal = "withdrawal";
}

/// <summary>Correction d'un bilan, qui reste lui-même inchangé. Ajout seulement.</summary>
public sealed class CampaignAdjustment : StationEntity
{
    public required Guid ClosureId { get; init; }

    /// <summary>Rang dans la clôture, à partir de 1.</summary>
    public required int Number { get; init; }

    public required string Kind { get; init; }

    public required Guid PlacementId { get; init; }

    /// <summary>JSON du <see cref="ClosedAiring"/> ajouté ou retiré.</summary>
    public required string Airing { get; init; }

    public string? Reason { get; init; }

    /// <summary>Nul : le portail.</summary>
    public Guid? CreatedById { get; init; }
}

public static class AdClosureRules
{
    public const int MaxReasonLength = 500;

    /// <summary>
    /// Passages retenus : ceux du bilan, plus les preuves tardives, moins les retraits. Ordre de diffusion.
    /// </summary>
    public static IReadOnlyList<ClosedAiring> Retained(
        IEnumerable<ClosedAiring> frozen, IEnumerable<(string Kind, ClosedAiring Airing)> adjustments)
    {
        var airings = frozen.ToDictionary(a => a.Id);
        foreach (var (kind, airing) in adjustments)
        {
            if (kind == AdjustmentKind.Withdrawal)
            {
                airings.Remove(airing.Id);
            }
            else
            {
                airings[airing.Id] = airing;
            }
        }

        return [.. airings.Values.OrderBy(a => a.At).ThenBy(a => a.Id)];
    }
}
