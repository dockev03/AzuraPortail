using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Ads;

/// <summary>Alerte de capacité (PUB-01) : les écrans qui restent suffisent-ils aux passages prévus ?</summary>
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
        var templates = await db.AdBreakTemplates.AsNoTracking().Where(t => t.IsActive)
            .ToListAsync(cancellationToken);
        var jingleIds = templates.SelectMany(t => new[] { t.OpeningJingleId, t.ClosingJingleId }).Distinct().ToList();
        var jingles = await db.AudioAssets.Where(a => jingleIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, a => a.DurationMs, cancellationToken);
        var screens = templates
            // Un jingle retiré ou pas encore vérifié : l'écran ne peut pas passer.
            .Where(t => jingles.GetValueOrDefault(t.OpeningJingleId) is not null
                && jingles.GetValueOrDefault(t.ClosingJingleId) is not null)
            .Select(t => new AdScreen(
                t.Days,
                t.Time,
                TimeSpan.FromMinutes(t.ToleranceMinutes),
                TimeSpan.FromSeconds(t.MaxSeconds),
                TimeSpan.FromSeconds(t.MaxSeconds) - TimeSpan.FromMilliseconds(
                    jingles[t.OpeningJingleId]!.Value + jingles[t.ClosingJingleId]!.Value)))
            .ToList();

        var spot = campaignId is null
            ? null
            : await db.Spots
                .Where(s => s.CampaignId == campaignId && s.Status != SpotStatus.Rejected)
                .Join(db.AudioAssets.Where(a => a.Status == AudioStatus.Ready && a.DurationMs != null),
                    s => s.AudioAssetId, a => a.Id, (s, a) => a.DurationMs)
                .MinAsync(cancellationToken);
        var rule = await rules.OfAsync(sector, cancellationToken);
        return AdBreakRules.Capacity(
            start, end, windows, screens, rule.Forbidden,
            spot is { } ms ? TimeSpan.FromMilliseconds(ms) : AdBreakRules.AssumedSpot,
            clock);
    }
}
