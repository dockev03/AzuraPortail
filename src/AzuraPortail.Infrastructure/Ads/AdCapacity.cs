using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Ads;

/// <summary>
/// Alerte de capacité (PUB-01) : passages déjà acquis et écrans qui restent suffisent-ils aux passages prévus ?
/// </summary>
public sealed class AdCapacity(PortalDbContext db, AdRuleBook rules, TimeProvider timeProvider)
{
    /// <param name="campaignId">Campagne existante, pour la durée de ses spots. Nulle à la saisie.</param>
    public async Task<int> CountAsync(
        string sector,
        DateOnly start,
        DateOnly end,
        IReadOnlyList<DayWindow> windows,
        Guid? campaignId,
        CancellationToken cancellationToken)
    {
        var zone = await db.Stations.Select(s => s.TimeZone).SingleAsync(cancellationToken);
        var clock = StationClock.TryCreate(zone, timeProvider)!;
        // Un jingle retiré ou pas encore vérifié : l'écran ne peut pas passer.
        var screens = (await AdScreenList.LoadAsync(db, cancellationToken))
            .Where(s => s.SpotRoomMs is not null)
            .Select(s => new AdScreen(
                s.Template.Days,
                s.Template.Time,
                TimeSpan.FromMinutes(s.Template.ToleranceMinutes),
                TimeSpan.FromSeconds(s.Template.MaxSeconds),
                TimeSpan.FromMilliseconds(s.SpotRoomMs!.Value)))
            .ToList();

        var spot = campaignId is null
            ? null
            : await db.Spots
                .Where(s => s.CampaignId == campaignId && s.Status != SpotStatus.Rejected)
                .Join(db.AudioAssets.Where(a => a.Status == AudioStatus.Ready && a.DurationMs != null),
                    s => s.AudioAssetId, a => a.Id, (s, a) => a.DurationMs)
                .MinAsync(cancellationToken);
        var rule = await rules.OfAsync(sector, cancellationToken);
        // Diffusés, ou attendus dans un écran dont l'heure est passée. Les manqués sont à refaire.
        var acquired = campaignId is null
            ? 0
            : await db.AdPlacements.CountAsync(
                p => p.CampaignId == campaignId && (p.Status == AdPlacementStatus.Aired
                    || (p.Status == AdPlacementStatus.Planned
                        && db.AdBreaks.Any(b => b.Id == p.AdBreakId && b.DueAt <= clock.UtcNow))),
                cancellationToken);
        return acquired + AdBreakRules.Capacity(
            start, end, windows, screens, rule.Forbidden,
            spot is { } ms ? TimeSpan.FromMilliseconds(ms) : AdBreakRules.AssumedSpot,
            clock);
    }
}
