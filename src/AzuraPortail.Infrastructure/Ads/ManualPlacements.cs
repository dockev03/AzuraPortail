using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Ads;

/// <summary>Un spot proposé pour un écran. <paramref name="Reason"/> : ce qui l'en écarte, nul s'il peut y aller.</summary>
public sealed record ManualCandidate(
    Guid SpotId, Guid CampaignId, string Campaign, string Advertiser, string Spot, int DurationMs, string? Reason);

/// <summary>
/// Placer ou retirer un spot à la main (PUB-04). Le placement est rejoué dans la même transaction : l'antenne ne voit
/// jamais un écran qui enfreint une règle. Un refus n'écrit rien. Les résultats sont nuls quand c'est fait, sinon
/// <see cref="Unknown"/>, <see cref="Frozen"/> ou un <see cref="PlacementReason"/>.
/// </summary>
public sealed class ManualPlacements(
    PortalDbContext db, AdRuleBook rules, PlaceAds placement, AuditLog audit, TimeProvider timeProvider)
{
    public const string Unknown = "unknown";

    public const string Frozen = PlacementReason.Frozen;

    public async Task<string?> AddAsync(Guid breakId, Guid spotId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await PlaceAds.LockAsync(db, cancellationToken);
        var (refusal, screen, clock, frozenUntil) = await OpenAsync(breakId, cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        var spot = await db.Spots.SingleOrDefaultAsync(s => s.Id == spotId, cancellationToken);
        if (spot is null)
        {
            return Unknown;
        }

        var version = await db.AudioVersions
            .SingleOrDefaultAsync(v => v.Id == spot.ApprovedVersionId, cancellationToken);
        if (spot.Status != SpotStatus.Approved || version?.DurationMs is not { } duration)
        {
            return PlacementReason.NoSpot;
        }

        var row = screen!.Placements.SingleOrDefault(p => p.CampaignId == spot.CampaignId);
        if (row is null)
        {
            row = new AdPlacement
            {
                AdBreakId = screen.Id,
                Position = screen.Placements.Count == 0 ? 0 : screen.Placements.Max(p => p.Position) + 1,
                CampaignId = spot.CampaignId,
                SpotId = spot.Id,
                DurationMs = duration,
            };
            db.AdPlacements.Add(row);
        }

        row.SpotId = spot.Id;
        row.DurationMs = duration;
        row.AudioVersionId = version.Id;
        row.ManualAt = timeProvider.GetUtcNow();
        row.Status = AdPlacementStatus.Planned;
        row.MakesGoodId = await ToMakeGoodAsync(screen.StationId, row, frozenUntil, clock!, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        var rejected = await placement.PlaceAsync(screen.StationId, clock!, cancellationToken);
        var mine = rejected.FirstOrDefault(
            r => (r.TemplateId, r.Date, r.CampaignId) == (screen.TemplateId, screen.Date, spot.CampaignId));
        if (mine is not null)
        {
            return mine.Reason;
        }

        if (db.Entry(row).State == EntityState.Detached)
        {
            return Unknown; // Écran type retiré ou déplacé entre-temps : l'écran n'existe plus.
        }

        await CommitAsync(AuditActions.AdSpotPlaced, screen, spot.CampaignId, spot.Id, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    public async Task<string?> RemoveAsync(Guid breakId, Guid campaignId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await PlaceAds.LockAsync(db, cancellationToken);
        var (refusal, screen, clock, _) = await OpenAsync(breakId, cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        var row = screen!.Placements.SingleOrDefault(p => p.CampaignId == campaignId
            && p.Status is AdPlacementStatus.Planned or AdPlacementStatus.Cancelled);
        if (row is null)
        {
            return Unknown;
        }

        row.Status = AdPlacementStatus.Excluded;
        row.ManualAt = null;
        row.MakesGoodId = null;
        await db.SaveChangesAsync(cancellationToken);
        await placement.PlaceAsync(screen.StationId, clock!, cancellationToken);
        await CommitAsync(AuditActions.AdSpotExcluded, screen, campaignId, row.SpotId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>
    /// Les spots validés des campagnes en période, jugés sur ce seul écran avec les règles du placement. Les spots
    /// automatiques ne gênent pas : ils laissent la place.
    /// </summary>
    public async Task<(string? Refusal, IReadOnlyList<ManualCandidate> Candidates)> CandidatesAsync(
        Guid breakId, CancellationToken cancellationToken)
    {
        var (refusal, screen, clock, frozenUntil) = await OpenAsync(breakId, cancellationToken);
        if (refusal is not null)
        {
            return (refusal, []);
        }

        var room = (await AdScreenList.LoadAsync(db, cancellationToken))
            .FirstOrDefault(t => t.Template.Id == screen!.TemplateId);
        if (room is null)
        {
            return (Unknown, []);
        }

        var clearance = await AdClearance.LoadAsync(db, rules, screen!.StationId, clock!, cancellationToken);
        var missed = await placement.MissedAsync(screen.StationId, frozenUntil, clock!, cancellationToken);
        // Ce qui est pris ailleurs : passé ou gelé, et à la main sur les autres écrans.
        var taken = await db.AdPlacements
            .Where(p => p.AdBreakId != screen.Id
                && (p.Status == AdPlacementStatus.Planned || p.Status == AdPlacementStatus.Aired)
                && db.AdBreaks.Any(b => b.Id == p.AdBreakId && b.StationId == screen.StationId
                    && (b.DueAt < frozenUntil || p.ManualAt != null)))
            .GroupBy(p => p.CampaignId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
        List<PlacementCampaign> campaigns = [.. clearance.Campaigns
            .Where(c => c.StartDate <= screen.Date && c.EndDate >= screen.Date)
            .Select(c => c with { AlreadyPlaced = taken.GetValueOrDefault(c.Id) })];
        var ids = campaigns.Select(c => c.Id).ToList();
        var names = await db.Campaigns.Where(c => ids.Contains(c.Id))
            .Join(db.Advertisers, c => c.AdvertiserId, a => a.Id,
                (c, a) => new { c.Id, c.Name, Advertiser = a.Name })
            .ToDictionaryAsync(c => c.Id, cancellationToken);
        var spotIds = campaigns.SelectMany(c => c.Spots).Select(s => s.Id).ToList();
        var titles = await db.Spots.Where(s => spotIds.Contains(s.Id))
            .Join(db.AudioAssets, s => s.AudioAssetId, a => a.Id, (s, a) => new { s.Id, a.Title })
            .ToDictionaryAsync(s => s.Id, s => s.Title, cancellationToken);
        var manual = PlaceAds.ByHand(screen, missed);
        var candidates = campaigns.SelectMany(c => c.Spots.Select(spot =>
        {
            var at = timeProvider.GetUtcNow();
            var wanted = new PlacementBreak(
                screen.TemplateId,
                screen.Date,
                TimeOnly.FromTimeSpan(clock!.ToLocal(screen.DueAt).TimeOfDay),
                screen.DueAt,
                screen.WindowEnd - screen.DueAt,
                TimeSpan.FromSeconds(screen.MaxSeconds),
                room.SpotRoomMs ?? 0,
                screen.Issue,
                Manual: [.. manual.Where(m => m.CampaignId != c.Id), new ManualSpot(c.Id, spot.Id, at)]);
            var result = PlacementEngine.Run(
                new(clock.Today, screen.Date, [wanted], campaigns, clearance.Forbidden), clock);
            return new ManualCandidate(spot.Id, c.Id, names[c.Id].Name, names[c.Id].Advertiser, titles[spot.Id],
                spot.DurationMs, result.Rejected.FirstOrDefault(r => r.CampaignId == c.Id)?.Reason);
        }));
        return (null, [.. candidates.OrderBy(c => c.Campaign).ThenBy(c => c.Spot).ThenBy(c => c.SpotId)]);
    }

    /// <summary>L'écran, s'il peut encore changer : ni gelé, ni commencé, ni détenu par un studio muet (ADR-46).</summary>
    private async Task<(string? Refusal, AdBreak? Screen, StationClock? Clock, DateTimeOffset FrozenUntil)> OpenAsync(
        Guid breakId, CancellationToken cancellationToken)
    {
        var screen = await db.AdBreaks.Include(b => b.Placements)
            .SingleOrDefaultAsync(b => b.Id == breakId, cancellationToken);
        var station = screen is null
            ? null
            : await db.Stations.AsNoTracking().SingleAsync(s => s.Id == screen.StationId, cancellationToken);
        if (screen is null || StationClock.TryCreate(station!.TimeZone, timeProvider) is not { } clock)
        {
            return (Unknown, null, null, default);
        }

        var frozenUntil = await placement.FrozenUntilAsync(screen.StationId, clock.UtcNow, cancellationToken);
        return screen.DueAt < frozenUntil || screen.LockedAt is not null
            ? (Frozen, null, null, default)
            : (null, screen, clock, frozenUntil);
    }

    /// <summary>Le plus ancien manqué de la campagne sans remplaçant à la main : ce spot le rattrape.</summary>
    private async Task<Guid?> ToMakeGoodAsync(
        Guid stationId, AdPlacement row, DateTimeOffset frozenUntil, StationClock clock,
        CancellationToken cancellationToken)
    {
        var covered = await db.AdPlacements
            .Where(p => p.CampaignId == row.CampaignId && p.Id != row.Id && p.ManualAt != null
                && p.Status == AdPlacementStatus.Planned && p.MakesGoodId != null)
            .Select(p => p.MakesGoodId!.Value)
            .ToListAsync(cancellationToken);
        var missed = await placement.MissedAsync(stationId, frozenUntil, clock, cancellationToken);
        return missed[row.CampaignId].Where(m => !covered.Contains(m.Id)).Select(m => (Guid?)m.Id).FirstOrDefault();
    }

    private async Task CommitAsync(
        string action, AdBreak screen, Guid campaignId, Guid spotId, CancellationToken cancellationToken)
    {
        audit.Add(screen.StationId, action, "ad_break", screen.Id, screen.Name,
            after: new { screen.Date, campaignId, spotId });
        await db.SaveChangesAsync(cancellationToken);
    }
}
