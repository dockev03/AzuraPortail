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

    /// <summary>Retirée de cet écran à la main.</summary>
    public const string Excluded = "excluded";

    /// <summary>Spot à la main : campagne en brouillon, en pause ou annulée.</summary>
    public const string Campaign = "campaign";

    /// <summary>Spot à la main : tous les passages commandés sont déjà pris.</summary>
    public const string Quota = "quota";
}

/// <summary>Un spot validé, avec la durée de sa version validée.</summary>
public sealed record PlacementSpot(
    Guid Id, int DurationMs, int Weight, DateOnly? ValidFrom, DateOnly? ValidUntil, Guid VersionId = default)
{
    public bool IsValidOn(DateOnly date) => !(date < ValidFrom) && !(date > ValidUntil);
}

public sealed record PlacementWindow(DayWindow Window, int Weight);

/// <summary>Un passage manqué à replacer, à son heure d'origine.</summary>
public sealed record MissedAiring(Guid Id, DateOnly Date, TimeOnly Time);

/// <summary>
/// <paramref name="AlreadyPlaced"/> : passages diffusés, ou attendus dans un écran passé ou gelé : à ne plus placer.
/// <paramref name="Missed"/> : manqués sans remplaçant, du plus ancien au plus récent.
/// </summary>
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
    int AlreadyPlaced = 0,
    IReadOnlyList<MissedAiring>? Missed = null);

/// <summary>Un passage que le moteur ne touche pas : il occupe sa place et compte pour les règles.</summary>
public sealed record KeptPlacement(Guid CampaignId, Guid AdvertiserId, string Sector, int DurationMs);

/// <summary>
/// Un passage placé à la main (PUB-04), saisi à <paramref name="At"/>. <paramref name="MakesGoodId"/> : manqué qu'il
/// rattrape.
/// </summary>
public sealed record ManualSpot(Guid CampaignId, Guid SpotId, DateTimeOffset At = default, Guid? MakesGoodId = null);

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
    IReadOnlyList<KeptPlacement>? Kept = null,
    IReadOnlyList<ManualSpot>? Manual = null,
    IReadOnlyList<Guid>? Excluded = null);

/// <summary>
/// Tout ce dont dépend le résultat. Les passages à la main sont jugés dans l'ordre de leur saisie : un nouveau ne
/// déloge jamais un ancien.
/// Les écrans vont jusqu'à la fin des campagnes, pour répartir leurs passages ;
/// seuls ceux d'ici <paramref name="Until"/> (compris) reçoivent des spots.
/// </summary>
public sealed record PlacementInput(
    DateOnly Today,
    DateOnly Until,
    IReadOnlyList<PlacementBreak> Breaks,
    IReadOnlyList<PlacementCampaign> Campaigns,
    IReadOnlyDictionary<string, IReadOnlyList<DayWindow>> Forbidden);

/// <summary><paramref name="MakesGoodId"/> : passage manqué que celui-ci rattrape.</summary>
public sealed record PlacedSpot(
    Guid TemplateId, DateOnly Date, int Position, Guid CampaignId, Guid SpotId, int DurationMs,
    Guid? MakesGoodId = null);

/// <summary><paramref name="Unreplaced"/> : manqués restés sans remplaçant, compris dans <paramref name="Missing"/>.</summary>
public sealed record PlacementShortfall(
    Guid CampaignId, int Missing, IReadOnlyDictionary<string, int> Reasons, IReadOnlyList<Guid> Unreplaced);

/// <summary>Passage à la main qui enfreint une règle dure : il sort de l'écran, voir <see cref="PlacementReason"/>.</summary>
public sealed record RejectedSpot(Guid TemplateId, DateOnly Date, Guid CampaignId, string Reason);

/// <summary><paramref name="Placed"/> comprend les passages à la main acceptés, sur leur écran.</summary>
public sealed record PlacementResult(
    IReadOnlyList<PlacedSpot> Placed,
    IReadOnlyList<PlacementShortfall> Shortfalls,
    IReadOnlyList<RejectedSpot> Rejected);
