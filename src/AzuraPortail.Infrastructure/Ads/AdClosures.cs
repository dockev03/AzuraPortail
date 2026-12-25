using System.Text.Json;
using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Audit;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Ads;

/// <summary>Clôture des campagnes et ajustements (PUB-10).</summary>
public sealed class AdClosures(
    PortalDbContext db, AdProof proofs, ClosureReader closures, AuditLog audit, TimeProvider timeProvider)
{
    public async Task<ClosureOutcome> CloseAsync(Guid campaignId, Guid userId, CancellationToken cancellationToken)
    {
        // Le verrou de la publicité : rien ne juge un passage pendant que le bilan s'écrit.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await PlaceAds.LockAsync(db, cancellationToken);
        if (await db.Campaigns.SingleOrDefaultAsync(c => c.Id == campaignId, cancellationToken) is not { } campaign)
        {
            return ClosureOutcome.NotFound;
        }

        if (campaign.Status == CampaignStatus.Closed || campaign.ApprovedAt is null)
        {
            return ClosureOutcome.WrongState;
        }

        var proof = (await proofs.LiveAsync(campaignId, cancellationToken))!;
        if (!proof.IsFinal)
        {
            return ClosureOutcome.NotFinal;
        }

        var advertiser = await db.Advertisers.IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(a => a.Id == campaign.AdvertiserId, cancellationToken);
        var statuses = await db.AdPlacements.AsNoTracking().Where(p => p.CampaignId == campaignId)
            .OrderBy(p => p.Id).Select(p => new { p.Id, p.Status }).ToListAsync(cancellationToken);
        var content = new ClosureContent(
            proof.Station,
            proof.Slogan,
            proof.TimeZone,
            new ClosedCampaign(
                campaign.Id, campaign.Name, campaign.ExternalRef, campaign.StartDate, campaign.EndDate,
                campaign.PlannedAirings, campaign.Status == CampaignStatus.Cancelled),
            new ClosedAdvertiser(advertiser.Id, advertiser.Name, advertiser.ExternalRef),
            [.. proof.Airings.Select(a => Freeze(a, proof))],
            [.. statuses.Where(s => s.Status == AdPlacementStatus.Missed).Select(s => s.Id)],
            [.. statuses.Where(s => s.Status == AdPlacementStatus.MadeGood).Select(s => s.Id)]);
        var now = timeProvider.GetUtcNow();
        var closure = new CampaignClosure
        {
            StationId = campaign.StationId,
            CampaignId = campaign.Id,
            ClosedAt = now,
            ClosedById = userId,
            Content = JsonSerializer.Serialize(content, ClosureReader.Json),
        };
        db.CampaignClosures.Add(closure);
        var before = campaign.Status;
        campaign.Status = CampaignStatus.Closed;
        campaign.ClosedAt = now;
        // La version change : une saisie lue avant la clôture ne peut plus la remettre en brouillon.
        campaign.Revision++;
        audit.Add(campaign.StationId, AuditActions.CampaignClosed, "campaign", campaign.Id, campaign.Name,
            new { Status = before }, new { ClosureId = closure.Id, Airings = content.Airings.Count });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Modifiée pendant le calcul du bilan : rien n'est clos.
            return ClosureOutcome.WrongState;
        }

        await transaction.CommitAsync(cancellationToken);
        return ClosureOutcome.Done;
    }

    /// <summary>Retire un passage retenu. Le bilan figé ne change pas.</summary>
    public async Task<ClosureOutcome> WithdrawAsync(
        Guid campaignId, Guid placementId, string reason, Guid userId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await PlaceAds.LockAsync(db, cancellationToken);
        if (await closures.OfCampaignAsync(campaignId, cancellationToken) is not { } closure)
        {
            return ClosureOutcome.NotFound;
        }

        if (closure.Retained.FirstOrDefault(a => a.Id == placementId) is not { } airing)
        {
            return ClosureOutcome.WrongState;
        }

        var campaign = await db.Campaigns.SingleAsync(c => c.Id == campaignId, cancellationToken);
        Add(campaign.StationId, closure.Id, closure.Adjustments.Count + 1, AdjustmentKind.Withdrawal,
            airing, reason, userId);
        audit.Add(campaign.StationId, AuditActions.CampaignAdjusted, "campaign", campaign.Id, campaign.Name,
            after: new { ClosureId = closure.Id, AiringId = placementId, airing.At, Reason = reason });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ClosureOutcome.Done;
    }

    /// <summary>
    /// Preuves arrivées après la clôture : un ajustement par passage, une seule fois. Appelé sous le verrou de la
    /// publicité, les preuves déjà enregistrées.
    /// </summary>
    public async Task AddLateProofsAsync(
        IReadOnlyCollection<Guid> campaignIds, CancellationToken cancellationToken)
    {
        var closed = await db.CampaignClosures.AsNoTracking()
            .Where(c => campaignIds.Contains(c.CampaignId)).Select(c => c.CampaignId)
            .ToListAsync(cancellationToken);
        foreach (var campaignId in closed)
        {
            var closure = (await closures.OfCampaignAsync(campaignId, cancellationToken))!;
            var known = closure.Content.Airings.Select(a => a.Id)
                .Concat(closure.Adjustments.Select(a => a.Airing.Id)).ToHashSet();
            var proof = (await proofs.LiveAsync(campaignId, cancellationToken))!;
            var campaign = await db.Campaigns.SingleAsync(c => c.Id == campaignId, cancellationToken);
            var number = closure.Adjustments.Count;
            foreach (var late in proof.Airings.Where(a => !known.Contains(a.PlacementId)))
            {
                var airing = Freeze(late, proof);
                Add(campaign.StationId, closure.Id, ++number, AdjustmentKind.LateProof, airing, null, null);
                audit.Add(campaign.StationId, AuditActions.CampaignAdjusted, "campaign", campaign.Id, campaign.Name,
                    after: new { ClosureId = closure.Id, AiringId = airing.Id, airing.At });
            }
        }
    }

    private void Add(
        Guid stationId, Guid closureId, int number, string kind, ClosedAiring airing, string? reason, Guid? userId) =>
        db.CampaignAdjustments.Add(new CampaignAdjustment
        {
            StationId = stationId,
            ClosureId = closureId,
            Number = number,
            Kind = kind,
            PlacementId = airing.Id,
            Airing = JsonSerializer.Serialize(airing, ClosureReader.Json),
            Reason = reason,
            CreatedById = userId,
        });

    private static ClosedAiring Freeze(ProofAiring airing, Proof proof) => new(
        airing.PlacementId,
        airing.At is { } at ? proof.Clock.ToLocal(at) : null,
        airing.EndedAt is { } end ? proof.Clock.ToLocal(end) : null,
        airing.DurationMs,
        airing.Spot,
        airing.IsLive switch { true => "live", false => "h24", null => null },
        airing.Listeners,
        airing.OnStream);
}
