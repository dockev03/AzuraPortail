using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Ads;

/// <summary>Ce qui a le droit de passer maintenant : même réponse pour le placement et pour l'envoi à l'antenne.</summary>
internal sealed class AdClearance(
    IReadOnlyList<PlacementCampaign> campaigns,
    IReadOnlyDictionary<string, IReadOnlyList<DayWindow>> forbidden,
    StationClock clock)
{
    private readonly Dictionary<Guid, PlacementCampaign> _byId = campaigns.ToDictionary(c => c.Id);

    /// <summary>Campagnes validées, avec leurs seuls spots validés. Celles finies hier comprises : un écran peut
    /// attendre au-delà de minuit.</summary>
    public IReadOnlyList<PlacementCampaign> Campaigns => campaigns;

    public IReadOnlyDictionary<string, IReadOnlyList<DayWindow>> Forbidden => forbidden;

    public static async Task<AdClearance> LoadAsync(
        PortalDbContext db, AdRuleBook rules, Guid stationId, StationClock clock, CancellationToken cancellationToken)
    {
        var oldest = clock.Today.AddDays(-1);
        var campaigns = await db.Campaigns.AsNoTracking().Include(c => c.Windows)
            .Where(c => c.StationId == stationId && c.Status == CampaignStatus.Approved && c.EndDate >= oldest)
            .ToListAsync(cancellationToken);
        var ids = campaigns.Select(c => c.Id).ToList();
        var advertiserIds = campaigns.Select(c => c.AdvertiserId).Distinct().ToList();
        var sectors = await db.Advertisers.Where(a => advertiserIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, a => a.Sector, cancellationToken);
        var spots = (await db.Spots.AsNoTracking()
                .Where(s => ids.Contains(s.CampaignId) && s.Status == SpotStatus.Approved)
                .Join(db.AudioVersions.Where(v => v.DurationMs != null), s => s.ApprovedVersionId, v => v.Id,
                    (s, v) => new
                    {
                        s.CampaignId,
                        Spot = new PlacementSpot(
                            s.Id, v.DurationMs!.Value, s.Weight, s.ValidFrom, s.ValidUntil, v.Id),
                    })
                .ToListAsync(cancellationToken))
            .ToLookup(s => s.CampaignId, s => s.Spot);
        return new(
            [.. campaigns.Select(c => new PlacementCampaign(
                c.Id,
                c.AdvertiserId,
                sectors[c.AdvertiserId],
                c.StartDate,
                c.EndDate,
                c.PlannedAirings,
                c.Priority,
                [.. c.Windows.Select(w => new PlacementWindow(new DayWindow(w.Days, w.Start, w.End), w.Weight))],
                [.. spots[c.Id]]))],
            (await rules.AllAsync(cancellationToken)).ToDictionary(r => r.Sector, r => r.Forbidden),
            clock);
    }

    /// <summary>
    /// Jusqu'où cet écran peut être avancé, pour passer à une coupure d'émission enregistrée (ADR-84), sans entrer dans
    /// une plage interdite à l'un de ses secteurs.
    /// </summary>
    public DateTimeOffset EarliestAt(AdBreak screen)
    {
        var sectors = screen.Placements.Where(p => p.Status == AdPlacementStatus.Planned)
            .Select(p => _byId.GetValueOrDefault(p.CampaignId)?.Sector).OfType<string>().Distinct().ToList();
        return AdBreakRules.EarliestAt([.. sectors.SelectMany(s => forbidden[s])], screen.DueAt, screen.WindowEnd, clock);
    }

    /// <summary>
    /// Campagne et spot toujours validés et en période, même fichier que celui validé, et tout le passage possible
    /// de l'écran permis par la règle du secteur.
    /// </summary>
    public bool MayAir(AdBreak screen, AdPlacement placement) =>
        _byId.TryGetValue(placement.CampaignId, out var campaign)
        && screen.Date >= campaign.StartDate && screen.Date <= campaign.EndDate
        && campaign.Spots.Any(s => s.Id == placement.SpotId && s.VersionId == placement.AudioVersionId
            && s.IsValidOn(screen.Date))
        && !AdBreakRules.IsForbidden(forbidden[campaign.Sector], screen.DueAt,
            screen.WindowEnd - screen.DueAt, TimeSpan.FromSeconds(screen.MaxSeconds), clock);
}
