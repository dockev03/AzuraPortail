using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Ads;

/// <summary>
/// Reporte sur chaque spot la preuve de son écran (PUB-06). Une preuve tardive corrige. Un passage manqué demande un
/// nouveau placement : il ne compte plus comme placé.
/// </summary>
public sealed class SettleAds(
    PortalDbContext db,
    AdRuleBook rules,
    AdNotifications notifications,
    AdClosures closures,
    TimeProvider timeProvider) : IJobHandler
{
    public const string Type = "ad.settle";

    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    /// <summary>Campagnes dont un passage vient d'être prouvé. Le service vit le temps d'un travail.</summary>
    private readonly HashSet<Guid> _newlyAired = [];

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await PlaceAds.LockAsync(db, cancellationToken);
        var station = await db.Stations.AsNoTracking().OrderBy(s => s.CreatedAt).FirstOrDefaultAsync(cancellationToken);
        if (station is null || StationClock.TryCreate(station.TimeZone, timeProvider) is not { } clock)
        {
            return;
        }

        var hasNewMiss = await SettleProvenAsync(station.Id, station.AdMinAiredPercent, clock, cancellationToken);
        hasNewMiss |= await SettleNeverSentAsync(station.Id, clock.UtcNow, cancellationToken);
        if (hasNewMiss)
        {
            db.Jobs.Add(PlaceAds.Request(clock.UtcNow));
        }

        await db.SaveChangesAsync(cancellationToken);
        if (_newlyAired.Count > 0)
        {
            // Une campagne close ne change pas : la preuve tardive devient un ajustement (PUB-10).
            await closures.AddLateProofsAsync(_newlyAired, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Écrans dont l'élément vient d'être jugé, ou jugé à nouveau.</summary>
    private async Task<bool> SettleProvenAsync(
        Guid stationId, int minPercent, StationClock clock, CancellationToken cancellationToken)
    {
        var judged = await db.AdBreaks.Include(b => b.Placements)
            .Where(b => b.StationId == stationId)
            .Join(
                db.PlayoutItems.Where(i => i.Status == PlayoutStatus.Aired || i.Status == PlayoutStatus.Partial
                    || i.Status == PlayoutStatus.Missed),
                b => b.PlayoutItemId, i => i.Id, (b, i) => new { Screen = b, Item = i })
            .Where(j => j.Screen.SettledAt == null || j.Item.SettledAt > j.Screen.SettledAt)
            .Select(j => new { j.Screen, j.Screen.Placements, j.Item.Id, j.Item.SettledAt, j.Item.Media })
            .AsSplitQuery()
            .ToListAsync(cancellationToken);
        var changed = false;
        foreach (var row in judged)
        {
            foreach (var placement in row.Screen.Placements.Where(p => p.Status != AdPlacementStatus.Excluded))
            {
                var sound = placement.AudioVersionId is null
                    ? null
                    : row.Media.FirstOrDefault(m => m.AudioVersionId == placement.AudioVersionId);
                var playedMs = sound?.PlayedMs ?? 0;
                if (playedMs > 0 && placement.PlayedMs is not > 0)
                {
                    await CheckHoursAsync(placement, row.Id, sound!.Position, clock, cancellationToken);
                }

                var before = placement.Status;
                if (AdAiring.Counts(playedMs, placement.DurationMs, minPercent))
                {
                    placement.Status = AdPlacementStatus.Aired;
                    if (before != AdPlacementStatus.Aired)
                    {
                        _newlyAired.Add(placement.CampaignId);
                    }
                }
                else if (before is not (AdPlacementStatus.Cancelled or AdPlacementStatus.MadeGood))
                {
                    placement.Status = AdPlacementStatus.Missed;
                }

                placement.PlayedMs = placement.Status == AdPlacementStatus.Cancelled ? null : playedMs;
                // Attendu puis diffusé : le compte est le même. Tout autre changement le modifie.
                changed |= placement.Status != before
                    && (before, placement.Status) != (AdPlacementStatus.Planned, AdPlacementStatus.Aired);
            }

            row.Screen.SettledAt = row.SettledAt;
            var madeGood = row.Screen.Placements.Where(p => p.Status == AdPlacementStatus.Aired)
                .Select(p => p.MakesGoodId).OfType<Guid>().ToList();
            foreach (var original in await db.AdPlacements.Where(p => madeGood.Contains(p.Id)).ToListAsync(cancellationToken))
            {
                // Diffusé finalement, par une preuve tardive : il le reste.
                original.Status = original.Status == AdPlacementStatus.Missed
                    ? AdPlacementStatus.MadeGood
                    : original.Status;
            }
        }

        return changed;
    }

    /// <summary>Jamais parti (AzuraCast injoignable, fichier illisible) : rien ne le prouvera.</summary>
    private async Task<bool> SettleNeverSentAsync(
        Guid stationId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var limit = now - PlanSettler.Grace;
        var late = await db.AdBreaks.Include(b => b.Placements)
            .Where(b => b.StationId == stationId && b.WindowEnd < limit
                && b.Placements.Any(p => p.Status == AdPlacementStatus.Planned)
                && !db.PlayoutItems.Any(i => i.Id == b.PlayoutItemId && i.Status != PlayoutStatus.Cancelled))
            .ToListAsync(cancellationToken);
        var changed = false;
        foreach (var placement in late.SelectMany(b => b.Placements).Where(p => p.Status == AdPlacementStatus.Planned))
        {
            placement.Status = AdPlacementStatus.Missed;
            placement.PlayedMs = 0;
            changed = true;
        }

        return changed;
    }

    /// <summary>
    /// L'envoi refuse un écran qui pourrait déborder sur une plage interdite, mais un son déjà remis à Liquidsoap
    /// avant un direct passe après lui. On ne peut que le constater, et prévenir.
    /// </summary>
    private async Task CheckHoursAsync(
        AdPlacement placement, Guid itemId, int position, StationClock clock, CancellationToken cancellationToken)
    {
        var sector = await db.Campaigns.IgnoreQueryFilters().Where(c => c.Id == placement.CampaignId)
            .Join(db.Advertisers.IgnoreQueryFilters(), c => c.AdvertiserId, a => a.Id, (_, a) => a.Sector)
            .SingleAsync(cancellationToken);
        var rule = await rules.OfAsync(sector, cancellationToken);
        if (rule.Forbidden.Count == 0)
        {
            return;
        }

        var plays = await db.Plays.AsNoTracking()
            .Where(p => p.PlanItemId == itemId && p.MediaPosition == position)
            .OrderBy(p => p.StartedAt)
            .ToListAsync(cancellationToken);
        if (plays.Find(p => AdBreakRules.IsForbidden(rule.Forbidden, p.StartedAt, p.EndedAt, clock)) is { } play)
        {
            await notifications.ForbiddenAiringAsync(placement, play.StartedAt, cancellationToken);
        }
    }
}
