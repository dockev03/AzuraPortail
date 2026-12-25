using System.Globalization;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Audio;
using AzuraPortail.Infrastructure.Notifications;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Ads;

/// <summary>Prévient les responsables : campagne ou spot à valider (SECURITY.md), passage hors plage autorisée.</summary>
public sealed class AdNotifications(
    PortalDbContext db, NotificationService notifications, TimeProvider timeProvider)
{
    public async Task CampaignSubmittedAsync(Campaign campaign, CancellationToken cancellationToken)
    {
        var advertiser = await db.Advertisers.Where(a => a.Id == campaign.AdvertiserId).Select(a => a.Name)
            .SingleAsync(cancellationToken);
        await NotifyAsync(
            campaign.StationId,
            NotificationType.AdCampaignSubmitted,
            new Dictionary<string, string> { ["label"] = campaign.Name, ["advertiser"] = advertiser },
            [campaign.SubmittedById],
            cancellationToken);
    }

    /// <summary>
    /// Un son vient d'être prêt à écouter. S'il est celui d'un spot en attente, les valideurs sont prévenus :
    /// avant, il n'y aurait rien à écouter.
    /// </summary>
    public async Task SoundReadyAsync(AudioAsset asset, CancellationToken cancellationToken)
    {
        if (asset is not { Kind: AudioKind.Spot, Status: AudioStatus.Ready }
            || await db.Spots.SingleOrDefaultAsync(s => s.AudioAssetId == asset.Id, cancellationToken)
                is not { Status: SpotStatus.Pending } spot)
        {
            return;
        }

        await SpotSubmittedAsync(spot, asset, cancellationToken);
    }

    public async Task SpotSubmittedAsync(Spot spot, AudioAsset asset, CancellationToken cancellationToken)
    {
        if (await db.Campaigns.SingleOrDefaultAsync(c => c.Id == spot.CampaignId, cancellationToken)
            is not { Status: not CampaignStatus.Cancelled } campaign)
        {
            return;
        }

        await NotifyAsync(
            spot.StationId,
            NotificationType.AdSpotSubmitted,
            new Dictionary<string, string> { ["label"] = asset.Title, ["campaign"] = campaign.Name },
            [spot.SubmittedById],
            cancellationToken);
    }

    /// <summary>À qui a saisi la campagne ; parti, aux autres commerciaux ; à défaut, aux responsables (PUB-08).</summary>
    public async Task UnreplacedAsync(Campaign campaign, int count, CancellationToken cancellationToken)
    {
        var users = await db.Users.Include(u => u.Grants)
            .Where(u => u.StationId == campaign.StationId && u.IsActive)
            .ToListAsync(cancellationToken);
        var recipients = users.Where(u => u.Id == campaign.SubmittedById).ToList();
        foreach (var roles in (Role[][])[[Role.Sales], [Role.Admin, Role.StationManager]])
        {
            recipients = recipients.Count > 0
                ? recipients
                : [.. users.Where(u => u.Grants.Any(g => roles.Contains(g.Role) && g.ShowId == null))];
        }

        var data = new Dictionary<string, string>
        {
            ["label"] = campaign.Name,
            ["count"] = count.ToString(CultureInfo.InvariantCulture),
            ["date"] = campaign.EndDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
        };
        foreach (var user in recipients)
        {
            await notifications.NotifyAsync(user, NotificationType.AdUnreplaced, data, cancellationToken);
        }
    }

    public async Task ForbiddenAiringAsync(
        AdPlacement placement, DateTimeOffset startedAt, CancellationToken cancellationToken)
    {
        var campaign = await db.Campaigns.IgnoreQueryFilters().SingleAsync(
            c => c.Id == placement.CampaignId, cancellationToken);
        await NotifyAsync(
            campaign.StationId,
            NotificationType.AdForbiddenAiring,
            new Dictionary<string, string>
            {
                ["campaign"] = campaign.Name,
                ["date"] = await db.LocalDateAsync(timeProvider, startedAt, cancellationToken),
            },
            [],
            cancellationToken);
    }

    private async Task NotifyAsync(
        Guid stationId,
        string type,
        IReadOnlyDictionary<string, string> data,
        Guid[] authors,
        CancellationToken cancellationToken)
    {
        var approvers = await db.Users.Include(u => u.Grants)
            .Where(u => u.StationId == stationId && u.IsActive && !authors.Contains(u.Id)
                && u.Grants.Any(g => (g.Role == Role.Admin || g.Role == Role.StationManager) && g.ShowId == null))
            .ToListAsync(cancellationToken);
        foreach (var user in approvers)
        {
            await notifications.NotifyAsync(user, type, data, cancellationToken);
        }
    }
}
