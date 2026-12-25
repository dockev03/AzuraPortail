namespace AzuraPortail.Core.Ads;

/// <summary>Codes stables : pourquoi une campagne n'est pas (de nouveau) dans un écran.</summary>
public static class PlacementReason
{
    /// <summary>Un jingle de l'écran manque ou n'est pas prêt.</summary>
    public const string Jingle = "jingle";

    /// <summary>Un changement d'heure pousse cet écran sur un autre.</summary>
    public const string Overlap = "overlap";

    public const string Frozen = "frozen";
    public const string Window = "window";
    public const string Sector = "sector";
    public const string NoSpot = "no_spot";
    public const string TooLong = "too_long";

    /// <summary>La campagne y passe déjà : une fois par écran au plus.</summary>
    public const string Used = "used";

    /// <summary>Une autre campagne du même annonceur y passe.</summary>
    public const string Advertiser = "advertiser";

    public const string Competitor = "competitor";
    public const string Full = "full";
}

/// <summary>Un spot validé, avec la durée de sa version validée.</summary>
public sealed record PlacementSpot(
    Guid Id, int DurationMs, int Weight, DateOnly? ValidFrom, DateOnly? ValidUntil, Guid VersionId = default)
{
    public bool IsValidOn(DateOnly date) => !(date < ValidFrom) && !(date > ValidUntil);
}

public sealed record PlacementWindow(DayWindow Window, int Weight);

/// <summary><paramref name="AlreadyPlaced"/> : passages diffusés, ou attendus dans un écran passé ou gelé : à ne plus placer.</summary>
public sealed record PlacementCampaign(
    Guid Id,
    Guid AdvertiserId,
    string Sector,
    DateOnly StartDate,
    DateOnly EndDate,
    int PlannedAirings,
    int Priority,
    IReadOnlyList<PlacementWindow> Windows,
    IReadOnlyList<PlacementSpot> Spots,
    int AlreadyPlaced = 0);

/// <summary>Un passage que le moteur ne touche pas : il occupe sa place et compte pour les règles.</summary>
public sealed record KeptPlacement(Guid CampaignId, Guid AdvertiserId, string Sector, int DurationMs);

/// <summary>
/// Un écran à venir. <paramref name="SpotRoomMs"/> : durée hors jingles. <paramref name="Issue"/> : motif qui le
/// rend inutilisable. Gelé, il ne reçoit plus rien.
/// </summary>
public sealed record PlacementBreak(
    Guid TemplateId,
    DateOnly Date,
    TimeOnly Time,
    DateTimeOffset DueAt,
    TimeSpan Tolerance,
    TimeSpan Maximum,
    long SpotRoomMs,
    string? Issue = null,
    bool IsFrozen = false,
    IReadOnlyList<KeptPlacement>? Kept = null);

/// <summary>
/// Tout ce dont dépend le résultat. Les écrans vont jusqu'à la fin des campagnes, pour répartir leurs passages ;
/// seuls ceux d'ici <paramref name="Until"/> (compris) reçoivent des spots.
/// </summary>
public sealed record PlacementInput(
    DateOnly Today,
    DateOnly Until,
    IReadOnlyList<PlacementBreak> Breaks,
    IReadOnlyList<PlacementCampaign> Campaigns,
    IReadOnlyDictionary<string, IReadOnlyList<DayWindow>> Forbidden);

public sealed record PlacedSpot(
    Guid TemplateId, DateOnly Date, int Position, Guid CampaignId, Guid SpotId, int DurationMs);

public sealed record PlacementShortfall(Guid CampaignId, int Missing, IReadOnlyDictionary<string, int> Reasons);

public sealed record PlacementResult(
    IReadOnlyList<PlacedSpot> Placed, IReadOnlyList<PlacementShortfall> Shortfalls);
