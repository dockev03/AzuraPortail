using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Statistics;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Ads;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Api;

/// <summary>Annonceurs, campagnes et spots (PUB-01, PUB-02).</summary>
public static partial class AdEndpoints
{
    private const int MaxListed = 500;

    public sealed record AdvertiserRequest(
        string Name, string Sector, string? Contact = null, string? ExternalRef = null);

    public sealed record AdvertiserView(
        Guid Id, string Name, string Sector, string? Contact, string? ExternalRef, int Campaigns);

    public sealed record WindowView(DayOfWeek[] Days, TimeOnly Start, TimeOnly End, int Weight = 1);

    public sealed record CampaignRequest(
        Guid AdvertiserId,
        string Name,
        DateOnly StartDate,
        DateOnly EndDate,
        int PlannedAirings,
        WindowView[] Windows,
        int Priority = 3,
        string? ExternalRef = null);

    /// <summary><paramref name="Phase"/> : le statut à montrer, calculé à la date de la station.</summary>
    public sealed record CampaignSummary(
        Guid Id,
        Guid AdvertiserId,
        string Advertiser,
        string Name,
        DateOnly StartDate,
        DateOnly EndDate,
        int PlannedAirings,
        int Priority,
        string Status,
        string Phase,
        int PendingSpots,
        int ApprovedSpots);

    public sealed record CampaignView(
        CampaignSummary Summary,
        string? ExternalRef,
        int Revision,
        IReadOnlyList<WindowView> Windows,
        IReadOnlyList<SpotView> Spots,
        bool CanEdit,
        bool CanApprove,
        string? Mention,
        int? Capacity,
        PlacementView? Placement);

    public sealed record SpotView(
        Guid Id,
        Guid SoundId,
        string Title,
        string SoundStatus,
        string? Rejection,
        int? DurationMs,
        int Weight,
        DateOnly? ValidFrom,
        DateOnly? ValidUntil,
        string Status,
        string? RejectionReason,
        Guid? VersionId,
        IReadOnlyList<AudioEndpoints.VersionView> Versions,
        IReadOnlyList<string> Warnings,
        bool CanApprove,
        string? EditStatus);

    public sealed record ApproveCampaignRequest(int Revision);

    public sealed record SpotRequest(int Weight, DateOnly? ValidFrom = null, DateOnly? ValidUntil = null);

    public sealed record SpotVersionRequest(Guid VersionId);

    public sealed record ApproveSpotRequest(Guid VersionId, bool MentionConfirmed = false);

    public sealed record RejectSpotRequest(string Reason);

    /// <param name="Aired">Prouvés à l'antenne, jamais déduits du planning.</param>
    /// <param name="Planned">À venir, ou passés en attente de preuve.</param>
    /// <param name="Missed">Manqués, rattrapés ou non : le remplaçant compte le jour où il passe.</param>
    public sealed record AiringDay(DateOnly Date, int Aired, int Planned, int Missed);

    public sealed record AiringWeek(DateOnly Today, IReadOnlyList<AiringDay> Days);

    public static void MapAds(this IEndpointRouteBuilder routes)
    {
        MapAdvertisers(routes.MapGroup("/api/advertisers"));
        var campaigns = routes.MapGroup("/api/campaigns");
        MapCampaigns(campaigns);
        MapSpots(campaigns.MapGroup("/{id:guid}/spots").AddEndpointFilter(KeepClosedUnchangedAsync));
        MapProof(campaigns.MapGroup("/{id:guid}/proof"));
        MapClosure(campaigns.MapGroup("/{id:guid}/closure"));
        MapClosures(routes.MapGroup("/api/closures"));
        MapAdBreaks(routes.MapGroup("/api/ad-breaks"));
        MapJingles(routes.MapGroup("/api/jingles"));
        MapRules(routes.MapGroup("/api/ad-rules"));
    }

    /// <summary>Les spots d'une campagne close s'écoutent encore, mais ne changent plus.</summary>
    private static async ValueTask<object?> KeepClosedUnchangedAsync(
        EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var request = context.HttpContext.Request;
        if (!HttpMethods.IsGet(request.Method)
            && Guid.TryParse(request.RouteValues["id"]?.ToString(), out var id)
            && await context.HttpContext.RequestServices.GetRequiredService<PortalDbContext>().Campaigns
                .AnyAsync(c => c.Id == id && c.Status == CampaignStatus.Closed, context.HttpContext.RequestAborted))
        {
            return Conflict(AdErrors.CampaignState);
        }

        return await next(context);
    }

    private static void MapAdvertisers(RouteGroupBuilder advertisers)
    {
        advertisers.MapGet("", async (PortalDbContext db, CancellationToken cancellationToken) =>
            await db.Advertisers.AsNoTracking().OrderBy(a => a.Name).ThenBy(a => a.Id)
                .Select(a => new AdvertiserView(
                    a.Id, a.Name, a.Sector, a.Contact, a.ExternalRef,
                    db.Campaigns.Count(c => c.AdvertiserId == a.Id)))
                .ToListAsync(cancellationToken))
            .RequireAccess(PortalAction.Campaigns, AccessLevel.Read);

        advertisers.MapPost("", async (
            AdvertiserRequest request,
            PortalDbContext db,
            AuditLog audit,
            CancellationToken cancellationToken) =>
        {
            if (!IsValid(request) || await db.FirstStationIdAsync(cancellationToken) is not { } stationId)
            {
                return Invalid();
            }

            var advertiser = new Advertiser
            {
                StationId = stationId,
                Name = request.Name.Trim(),
                Sector = request.Sector,
                Contact = Clean(request.Contact),
                ExternalRef = Clean(request.ExternalRef),
            };
            db.Advertisers.Add(advertiser);
            audit.Add(stationId, AuditActions.AdvertiserCreated, "advertiser", advertiser.Id, advertiser.Name,
                after: Snapshot(advertiser));
            await db.SaveChangesAsync(cancellationToken);
            return Results.Json(new { id = advertiser.Id }, statusCode: StatusCodes.Status201Created);
        }).RequireAccess(PortalAction.Campaigns, AccessLevel.Write);

        advertisers.MapPut("/{id:guid}", async (
            Guid id,
            AdvertiserRequest request,
            HttpContext context,
            PortalDbContext db,
            AuditLog audit,
            AdRuleBook rules,
            AdNotifications notifications,
            CancellationToken cancellationToken) =>
        {
            if (!IsValid(request))
            {
                return Invalid();
            }

            if (await db.Advertisers.SingleOrDefaultAsync(a => a.Id == id, cancellationToken) is not { } advertiser)
            {
                return NotFound();
            }

            var before = Snapshot(advertiser);
            var sectorChanged = advertiser.Sector != request.Sector;
            advertiser.Name = request.Name.Trim();
            advertiser.Sector = request.Sector;
            advertiser.Contact = Clean(request.Contact);
            advertiser.ExternalRef = Clean(request.ExternalRef);
            if (Snapshot(advertiser) == before)
            {
                return Results.NoContent();
            }

            // Le secteur décide des règles de diffusion : les campagnes repassent en validation.
            var resubmitted = new List<Campaign>();
            var reset = new List<Spot>();
            if (sectorChanged)
            {
                var userId = context.Features.GetRequiredFeature<SignedInUser>().UserId;
                var campaigns = await db.Campaigns
                    .Where(c => c.AdvertiserId == id && c.Status != CampaignStatus.Cancelled
                        && c.Status != CampaignStatus.Closed)
                    .ToListAsync(cancellationToken);
                foreach (var campaign in campaigns)
                {
                    if (campaign.Status != CampaignStatus.Draft)
                    {
                        resubmitted.Add(campaign);
                    }

                    Invalidate(campaign, userId);
                }

                // Le nouveau secteur impose une mention : les spots sont à revérifier.
                if ((await rules.OfAsync(request.Sector, cancellationToken)).Mention is not null)
                {
                    var ids = campaigns.Select(c => c.Id).ToList();
                    reset = await db.Spots
                        .Where(s => ids.Contains(s.CampaignId) && s.Status == SpotStatus.Approved)
                        .ToListAsync(cancellationToken);
                    reset.ForEach(spot => Resubmit(spot, userId));
                }
            }

            audit.Add(advertiser.StationId, AuditActions.AdvertiserUpdated, "advertiser", advertiser.Id,
                advertiser.Name, before, Snapshot(advertiser));
            return await SaveAsync(db, async () =>
            {
                foreach (var campaign in resubmitted)
                {
                    await notifications.CampaignSubmittedAsync(campaign, cancellationToken);
                }

                await NotifyResetAsync(db, notifications, reset, cancellationToken);
            }, cancellationToken);
        }).RequireAccess(PortalAction.Campaigns, AccessLevel.Write);

        advertisers.MapDelete("/{id:guid}", async (
            Guid id,
            PortalDbContext db,
            AuditLog audit,
            TimeProvider time,
            CancellationToken cancellationToken) =>
        {
            if (await db.Advertisers.SingleOrDefaultAsync(a => a.Id == id, cancellationToken) is not { } advertiser)
            {
                return NotFound();
            }

            if (await db.Campaigns.AnyAsync(c => c.AdvertiserId == id, cancellationToken))
            {
                return Conflict(AdErrors.AdvertiserInUse);
            }

            advertiser.DeletedAt = time.GetUtcNow();
            audit.Add(advertiser.StationId, AuditActions.AdvertiserDeleted, "advertiser", advertiser.Id,
                advertiser.Name, before: Snapshot(advertiser));
            await db.SaveChangesAsync(cancellationToken);
            return Results.NoContent();
        }).RequireAccess(PortalAction.Campaigns, AccessLevel.Write);
    }

    private static void MapCampaigns(RouteGroupBuilder campaigns)
    {
        campaigns.MapGet("", async (PortalDbContext db, TimeProvider time, CancellationToken cancellationToken) =>
        {
            var all = await db.Campaigns.AsNoTracking()
                .OrderByDescending(c => c.EndDate).ThenBy(c => c.Name).ThenBy(c => c.Id)
                .Take(MaxListed)
                .ToListAsync(cancellationToken);
            return await SummariesAsync(db, time, all, cancellationToken);
        }).RequireAccess(PortalAction.Campaigns, AccessLevel.Read);

        // La semaine en cours à la station, du lundi au dimanche, toutes campagnes réunies (PUB-06).
        campaigns.MapGet("/activity", async (
            PortalDbContext db, TimeProvider time, CancellationToken cancellationToken) =>
        {
            var today = (await SegmentEndpoints.ClockAsync(db, time, cancellationToken)).Today;
            var monday = StatSpan.Starts(StatSpan.Week, today, today).First();
            var end = monday.AddDays(7);
            var counts = await db.AdBreaks.AsNoTracking()
                .Where(b => b.Date >= monday && b.Date < end)
                .SelectMany(b => b.Placements, (b, p) => new { b.Date, p.Status })
                .GroupBy(p => new { p.Date, p.Status })
                .Select(g => new { g.Key.Date, g.Key.Status, Count = g.Count() })
                .ToListAsync(cancellationToken);

            // Retiré (« cancelled », « excluded ») : ni prévu ni manqué.
            int Count(DateOnly date, params string[] statuses) =>
                counts.Where(c => c.Date == date && statuses.Contains(c.Status)).Sum(c => c.Count);
            return Results.Ok(new AiringWeek(today,
            [
                .. Enumerable.Range(0, 7).Select(monday.AddDays).Select(date => new AiringDay(
                    date,
                    Count(date, AdPlacementStatus.Aired),
                    Count(date, AdPlacementStatus.Planned),
                    Count(date, AdPlacementStatus.Missed, AdPlacementStatus.MadeGood))),
            ]));
        }).RequireAccess(PortalAction.Campaigns, AccessLevel.Read);

        campaigns.MapGet("/{id:guid}", async (
            Guid id,
            HttpContext context,
            PortalDbContext db,
            TimeProvider time,
            AdRuleBook rules,
            AdCapacity capacity,
            CancellationToken cancellationToken) =>
        {
            if (await db.Campaigns.AsNoTracking().Include(c => c.Windows)
                    .SingleOrDefaultAsync(c => c.Id == id, cancellationToken) is not { } campaign)
            {
                return NotFound();
            }

            var user = context.Features.GetRequiredFeature<SignedInUser>();
            var summary = (await SummariesAsync(db, time, [campaign], cancellationToken))[0];
            var spots = await db.Spots.AsNoTracking().Where(s => s.CampaignId == id)
                .OrderBy(s => s.CreatedAt).ThenBy(s => s.Id).ToListAsync(cancellationToken);
            var assetIds = spots.Select(s => s.AudioAssetId).ToList();
            var assets = await db.AudioAssets.AsNoTracking().Where(a => assetIds.Contains(a.Id))
                .Include(a => a.Versions.OrderBy(v => v.Number))
                .ToDictionaryAsync(a => a.Id, cancellationToken);
            var sector = await db.Advertisers.Where(a => a.Id == campaign.AdvertiserId).Select(a => a.Sector)
                .SingleAsync(cancellationToken);
            int? available = summary.Phase
                is CampaignStatus.Ended or CampaignStatus.Cancelled or CampaignStatus.Closed
                ? null
                : await capacity.CountAsync(
                    sector, campaign.StartDate, campaign.EndDate, DayWindows(campaign.Windows), id, cancellationToken);
            return Results.Ok(new CampaignView(
                summary,
                campaign.ExternalRef,
                campaign.Revision,
                [.. campaign.Windows.OrderBy(w => w.Start).ThenBy(w => w.Days).Select(View)],
                [.. spots.Where(s => assets.ContainsKey(s.AudioAssetId))
                    .Select(s => View(s, assets[s.AudioAssetId], user))],
                user.Rights.Allows(PortalAction.Campaigns, AccessLevel.Write)
                    && campaign.Status is not (CampaignStatus.Cancelled or CampaignStatus.Closed),
                CanApprove(user, campaign.SubmittedById) && campaign.Status == CampaignStatus.Draft
                    && summary.Phase != CampaignStatus.Ended,
                (await rules.OfAsync(sector, cancellationToken)).Mention,
                available,
                // Jamais validée : rien n'a pu être placé.
                campaign.ApprovedAt is null
                    ? null
                    : await PlacementOfAsync(
                        db, await SegmentEndpoints.ClockAsync(db, time, cancellationToken), id, cancellationToken)));
        }).RequireAccess(PortalAction.Campaigns, AccessLevel.Read);

        // Dès la saisie : rien n'est enregistré.
        campaigns.MapPost("/capacity", async (
            CampaignRequest request,
            Guid? campaignId,
            PortalDbContext db,
            AdCapacity capacity,
            CancellationToken cancellationToken) =>
        {
            // Le nom n'est pas encore forcément saisi.
            if (!IsValid(request with { Name = "-" })
                || await db.Advertisers.SingleOrDefaultAsync(a => a.Id == request.AdvertiserId, cancellationToken)
                    is not { } advertiser)
            {
                return Invalid();
            }

            var available = await capacity.CountAsync(
                advertiser.Sector, request.StartDate, request.EndDate,
                DayWindows(Windows(Guid.Empty, request.Windows)), campaignId, cancellationToken);
            return Results.Ok(new { available });
        }).RequireAccess(PortalAction.Campaigns, AccessLevel.Read);

        campaigns.MapPost("", async (
            CampaignRequest request,
            HttpContext context,
            PortalDbContext db,
            AuditLog audit,
            AdNotifications notifications,
            CancellationToken cancellationToken) =>
        {
            if (!IsValid(request)
                || await db.Advertisers.SingleOrDefaultAsync(a => a.Id == request.AdvertiserId, cancellationToken)
                    is not { } advertiser)
            {
                return Invalid();
            }

            var userId = context.Features.GetRequiredFeature<SignedInUser>().UserId;
            var campaign = new Campaign
            {
                StationId = advertiser.StationId,
                AdvertiserId = advertiser.Id,
                Name = request.Name.Trim(),
                StartDate = request.StartDate,
                EndDate = request.EndDate,
                PlannedAirings = request.PlannedAirings,
                Priority = request.Priority,
                ExternalRef = Clean(request.ExternalRef),
                CreatedById = userId,
                SubmittedById = userId,
            };
            campaign.Windows.AddRange(Windows(campaign.Id, request.Windows));
            db.Campaigns.Add(campaign);
            audit.Add(campaign.StationId, AuditActions.CampaignCreated, "campaign", campaign.Id, campaign.Name,
                after: Snapshot(campaign));
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await notifications.CampaignSubmittedAsync(campaign, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Results.Json(new { id = campaign.Id }, statusCode: StatusCodes.Status201Created);
        }).RequireAccess(PortalAction.Campaigns, AccessLevel.Write);

        campaigns.MapPut("/{id:guid}", async (
            Guid id,
            CampaignRequest request,
            HttpContext context,
            PortalDbContext db,
            AuditLog audit,
            AdRuleBook rules,
            AdNotifications notifications,
            CancellationToken cancellationToken) =>
        {
            if (!IsValid(request)
                || !await db.Advertisers.AnyAsync(a => a.Id == request.AdvertiserId, cancellationToken))
            {
                return Invalid();
            }

            if (await db.Campaigns.Include(c => c.Windows).SingleOrDefaultAsync(c => c.Id == id, cancellationToken)
                is not { } campaign)
            {
                return NotFound();
            }

            if (campaign.Status is CampaignStatus.Cancelled or CampaignStatus.Closed)
            {
                return Conflict(AdErrors.CampaignState);
            }

            var before = Snapshot(campaign);
            var wasDraft = campaign.Status == CampaignStatus.Draft;
            var sector = await SectorAsync(db, campaign.AdvertiserId, cancellationToken);
            var windows = Windows(campaign.Id, request.Windows);
            var reset = new List<Spot>();
            var changed = campaign.AdvertiserId != request.AdvertiserId
                || campaign.StartDate != request.StartDate || campaign.EndDate != request.EndDate
                || campaign.PlannedAirings != request.PlannedAirings || campaign.Priority != request.Priority
                || !Keys(campaign.Windows).SequenceEqual(Keys(windows));

            campaign.AdvertiserId = request.AdvertiserId;
            campaign.Name = request.Name.Trim();
            campaign.StartDate = request.StartDate;
            campaign.EndDate = request.EndDate;
            campaign.PlannedAirings = request.PlannedAirings;
            campaign.Priority = request.Priority;
            campaign.ExternalRef = Clean(request.ExternalRef);
            if (changed)
            {
                db.CampaignWindows.RemoveRange(campaign.Windows);
                db.CampaignWindows.AddRange(windows);
                var userId = context.Features.GetRequiredFeature<SignedInUser>().UserId;
                Invalidate(campaign, userId);
                var newSector = await SectorAsync(db, request.AdvertiserId, cancellationToken);
                if (newSector != sector && (await rules.OfAsync(newSector, cancellationToken)).Mention is not null)
                {
                    reset = await db.Spots
                        .Where(s => s.CampaignId == id && s.Status == SpotStatus.Approved)
                        .ToListAsync(cancellationToken);
                    reset.ForEach(spot => Resubmit(spot, userId));
                }
            }
            else if (!db.ChangeTracker.HasChanges())
            {
                return Results.NoContent();
            }

            audit.Add(campaign.StationId, AuditActions.CampaignUpdated, "campaign", campaign.Id, campaign.Name,
                before, Snapshot(campaign));
            return await SaveAsync(db, async () =>
            {
                // Prévenir au retour en brouillon seulement, pas à chaque retouche.
                if (changed && !wasDraft)
                {
                    await notifications.CampaignSubmittedAsync(campaign, cancellationToken);
                }

                await NotifyResetAsync(db, notifications, reset, cancellationToken);
            }, cancellationToken);
        }).RequireAccess(PortalAction.Campaigns, AccessLevel.Write);

        campaigns.MapPost("/{id:guid}/approve", async (
            Guid id,
            ApproveCampaignRequest request,
            HttpContext context,
            PortalDbContext db,
            AuditLog audit,
            TimeProvider time,
            CancellationToken cancellationToken) =>
        {
            if (await db.Campaigns.SingleOrDefaultAsync(c => c.Id == id, cancellationToken) is not { } campaign)
            {
                return NotFound();
            }

            if (campaign.Status != CampaignStatus.Draft)
            {
                return Conflict(AdErrors.CampaignState);
            }

            if (campaign.Revision != request.Revision)
            {
                return Conflict(AdErrors.CampaignChanged);
            }

            var user = context.Features.GetRequiredFeature<SignedInUser>();
            if (!CanApprove(user, campaign.SubmittedById))
            {
                return ApiErrors.Problem(StatusCodes.Status403Forbidden, AdErrors.SelfApproval);
            }

            if (campaign.EndDate < (await SegmentEndpoints.ClockAsync(db, time, cancellationToken)).Today)
            {
                return Conflict(AdErrors.CampaignEnded);
            }

            campaign.Status = CampaignStatus.Approved;
            campaign.ApprovedById = user.UserId;
            campaign.ApprovedAt = time.GetUtcNow();
            audit.Add(campaign.StationId, AuditActions.CampaignApproved, "campaign", campaign.Id, campaign.Name,
                after: Snapshot(campaign));
            return await SaveAsync(db, cancellationToken);
        }).RequireAccess(PortalAction.ApproveCampaigns, AccessLevel.Write);

        MapTransition(
            campaigns, "pause", [CampaignStatus.Approved], CampaignStatus.Paused, AuditActions.CampaignPaused);
        MapTransition(
            campaigns, "resume", [CampaignStatus.Paused], CampaignStatus.Approved, AuditActions.CampaignResumed);
        MapTransition(
            campaigns, "cancel", [CampaignStatus.Draft, CampaignStatus.Approved, CampaignStatus.Paused],
            CampaignStatus.Cancelled, AuditActions.CampaignCancelled);

        // Seul un brouillon s'efface : ce qui a été validé s'annule et reste visible.
        campaigns.MapDelete("/{id:guid}", async (
            Guid id,
            PortalDbContext db,
            AuditLog audit,
            TimeProvider time,
            CancellationToken cancellationToken) =>
        {
            if (await db.Campaigns.SingleOrDefaultAsync(c => c.Id == id, cancellationToken) is not { } campaign)
            {
                return NotFound();
            }

            if (campaign.Status != CampaignStatus.Draft || campaign.ApprovedAt is not null)
            {
                return Conflict(AdErrors.CampaignState);
            }

            var now = time.GetUtcNow();
            var spots = await db.Spots.Where(s => s.CampaignId == id).ToListAsync(cancellationToken);
            var assetIds = spots.Select(s => s.AudioAssetId).ToList();
            foreach (var asset in await db.AudioAssets.Where(a => assetIds.Contains(a.Id))
                .ToListAsync(cancellationToken))
            {
                asset.DeletedAt = now;
            }

            spots.ForEach(s => s.DeletedAt = now);
            campaign.DeletedAt = now;
            audit.Add(campaign.StationId, AuditActions.CampaignDeleted, "campaign", campaign.Id, campaign.Name,
                before: Snapshot(campaign));
            return await SaveAsync(db, cancellationToken);
        }).RequireAccess(PortalAction.Campaigns, AccessLevel.Write);
    }

    private static void MapTransition(
        RouteGroupBuilder campaigns, string verb, string[] from, string to, string action) =>
        campaigns.MapPost($"/{{id:guid}}/{verb}", async (
            Guid id,
            PortalDbContext db,
            AuditLog audit,
            TimeProvider time,
            CancellationToken cancellationToken) =>
        {
            if (await db.Campaigns.SingleOrDefaultAsync(c => c.Id == id, cancellationToken) is not { } campaign)
            {
                return NotFound();
            }

            if (!from.Contains(campaign.Status))
            {
                return Conflict(AdErrors.CampaignState);
            }

            var today = (await SegmentEndpoints.ClockAsync(db, time, cancellationToken)).Today;
            if (campaign.Status != CampaignStatus.Draft && campaign.EndDate < today)
            {
                return Conflict(AdErrors.CampaignEnded);
            }

            var before = campaign.Status;
            campaign.Status = to;
            audit.Add(campaign.StationId, action, "campaign", campaign.Id, campaign.Name,
                new { Status = before }, new { campaign.Status });
            return await SaveAsync(db, cancellationToken);
        }).RequireAccess(PortalAction.Campaigns, AccessLevel.Write);

    private static void MapSpots(RouteGroupBuilder spots)
    {
        // Jamais d'adresse publique : chaque écoute passe par le contrôle des droits.
        spots.MapGet("/{spotId:guid}/preview", async (
            Guid id,
            Guid spotId,
            Guid? version,
            HttpContext context,
            PortalDbContext db,
            AudioStorage storage,
            CancellationToken cancellationToken) =>
        {
            if (await FindAsync(db, id, spotId, cancellationToken) is not var (_, asset)
                || asset.Status != AudioStatus.Ready)
            {
                return NotFound();
            }

            var wanted = version ?? asset.CurrentVersionId;
            var fileId = await db.AudioVersions.Where(v => v.AssetId == asset.Id && v.Id == wanted)
                .Select(v => (Guid?)v.FileId).SingleOrDefaultAsync(cancellationToken);
            var path = fileId is { } file ? storage.PreviewPath(file) : null;
            if (!File.Exists(path))
            {
                return NotFound();
            }

            context.Response.Headers.CacheControl = "private, no-cache";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(path, "audio/mpeg", enableRangeProcessing: true);
        }).RequireAccess(PortalAction.Campaigns, AccessLevel.Read);

        spots.MapPut("/{spotId:guid}", async (
            Guid id,
            Guid spotId,
            SpotRequest request,
            PortalDbContext db,
            AuditLog audit,
            CancellationToken cancellationToken) =>
        {
            if (request.Weight is < 1 or > CampaignRules.MaxWeight || request.ValidUntil < request.ValidFrom)
            {
                return Invalid();
            }

            if (await FindAsync(db, id, spotId, cancellationToken) is not var (spot, asset))
            {
                return NotFound();
            }

            var before = new { spot.Weight, spot.ValidFrom, spot.ValidUntil };
            var after = new { request.Weight, request.ValidFrom, request.ValidUntil };
            if (!before.Equals(new { after.Weight, after.ValidFrom, after.ValidUntil }))
            {
                (spot.Weight, spot.ValidFrom, spot.ValidUntil) = (request.Weight, request.ValidFrom, request.ValidUntil);
                audit.Add(spot.StationId, AuditActions.SpotUpdated, "spot", spot.Id, asset.Title, before, after);
                await db.SaveChangesAsync(cancellationToken);
            }

            return Results.NoContent();
        }).RequireAccess(PortalAction.Campaigns, AccessLevel.Write);

        // Avant ou après correction : changer de version annule la validation.
        spots.MapPut("/{spotId:guid}/version", async (
            Guid id,
            Guid spotId,
            SpotVersionRequest request,
            HttpContext context,
            PortalDbContext db,
            AuditLog audit,
            AdNotifications notifications,
            CancellationToken cancellationToken) =>
        {
            if (await FindAsync(db, id, spotId, cancellationToken) is not var (spot, asset)
                || asset.Status != AudioStatus.Ready
                || await db.AudioVersions.SingleOrDefaultAsync(
                    v => v.AssetId == asset.Id && v.Id == request.VersionId, cancellationToken) is not { } chosen)
            {
                return NotFound();
            }

            if (chosen.Id != asset.CurrentVersionId)
            {
                asset.Retain(chosen);
                Resubmit(spot, context.Features.GetRequiredFeature<SignedInUser>().UserId);
                audit.Add(spot.StationId, AuditActions.SpotUpdated, "spot", spot.Id, asset.Title,
                    after: new { Version = chosen.Number, chosen.Origin });
                await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
                await notifications.SpotSubmittedAsync(spot, asset, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }

            return Results.NoContent();
        }).RequireAccess(PortalAction.Campaigns, AccessLevel.Write);

        // Découpe (CHR-08) : la validation ne tombe que si la version découpée est choisie.
        spots.MapGet("/{spotId:guid}/peaks", async (
            Guid id,
            Guid spotId,
            HttpContext context,
            PortalDbContext db,
            AudioEdits edits,
            CancellationToken cancellationToken) =>
            await FindAsync(db, id, spotId, cancellationToken) is var (_, asset) && asset.Status == AudioStatus.Ready
                ? await AudioEndpoints.PeaksAsync(asset, context, edits, cancellationToken)
                : NotFound()).RequireAccess(PortalAction.Campaigns, AccessLevel.Write);

        spots.MapPost("/{spotId:guid}/edit", async (
            Guid id,
            Guid spotId,
            AudioEdit request,
            PortalDbContext db,
            AudioEdits edits,
            CancellationToken cancellationToken) =>
            await FindAsync(db, id, spotId, cancellationToken) is var (_, asset)
                ? await AudioEndpoints.EditAsync(asset, request, edits, cancellationToken)
                : NotFound()).RequireAccess(PortalAction.Campaigns, AccessLevel.Write);

        spots.MapPost("/{spotId:guid}/approve", async (
            Guid id,
            Guid spotId,
            ApproveSpotRequest request,
            HttpContext context,
            PortalDbContext db,
            AuditLog audit,
            AdRuleBook rules,
            TimeProvider time,
            CancellationToken cancellationToken) =>
        {
            if (await FindAsync(db, id, spotId, cancellationToken) is not var (spot, asset))
            {
                return NotFound();
            }

            if (asset.Status != AudioStatus.Ready)
            {
                return Conflict(AdErrors.SoundNotReady);
            }

            // On valide la version écoutée, pas celle qui l'a remplacée entre-temps.
            if (asset.CurrentVersionId != request.VersionId)
            {
                return Conflict(AdErrors.CampaignChanged);
            }

            var user = context.Features.GetRequiredFeature<SignedInUser>();
            if (!CanApprove(user, spot.SubmittedById, asset.OwnerId!.Value))
            {
                return ApiErrors.Problem(StatusCodes.Status403Forbidden, AdErrors.SelfApproval);
            }

            var advertiserId = await db.Campaigns.Where(c => c.Id == id).Select(c => c.AdvertiserId)
                .SingleAsync(cancellationToken);
            var sector = await SectorAsync(db, advertiserId, cancellationToken);
            if (!request.MentionConfirmed && (await rules.OfAsync(sector, cancellationToken)).Mention is not null)
            {
                return Conflict(AdErrors.MentionRequired);
            }

            spot.Status = SpotStatus.Approved;
            spot.ApprovedVersionId = request.VersionId;
            spot.DecidedById = user.UserId;
            spot.DecidedAt = time.GetUtcNow();
            spot.RejectionReason = null;
            audit.Add(spot.StationId, AuditActions.SpotApproved, "spot", spot.Id, asset.Title,
                after: new { spot.ApprovedVersionId });
            await db.SaveChangesAsync(cancellationToken);
            return Results.NoContent();
        }).RequireAccess(PortalAction.ApproveCampaigns, AccessLevel.Write);

        spots.MapPost("/{spotId:guid}/reject", async (
            Guid id,
            Guid spotId,
            RejectSpotRequest request,
            HttpContext context,
            PortalDbContext db,
            AuditLog audit,
            TimeProvider time,
            CancellationToken cancellationToken) =>
        {
            if (Clean(request.Reason) is not { Length: <= CampaignRules.MaxReasonLength } reason)
            {
                return Invalid();
            }

            if (await FindAsync(db, id, spotId, cancellationToken) is not var (spot, asset))
            {
                return NotFound();
            }

            spot.Status = SpotStatus.Rejected;
            spot.ApprovedVersionId = null;
            spot.DecidedById = context.Features.GetRequiredFeature<SignedInUser>().UserId;
            spot.DecidedAt = time.GetUtcNow();
            spot.RejectionReason = reason;
            audit.Add(spot.StationId, AuditActions.SpotRejected, "spot", spot.Id, asset.Title,
                after: new { Reason = reason });
            await db.SaveChangesAsync(cancellationToken);
            return Results.NoContent();
        }).RequireAccess(PortalAction.ApproveCampaigns, AccessLevel.Write);

        spots.MapDelete("/{spotId:guid}", async (
            Guid id,
            Guid spotId,
            PortalDbContext db,
            AuditLog audit,
            TimeProvider time,
            CancellationToken cancellationToken) =>
        {
            if (await FindAsync(db, id, spotId, cancellationToken) is not var (spot, asset))
            {
                return NotFound();
            }

            spot.DeletedAt = asset.DeletedAt = time.GetUtcNow();
            audit.Add(spot.StationId, AuditActions.SpotRemoved, "spot", spot.Id, asset.Title,
                before: new { spot.CampaignId, spot.Status });
            await db.SaveChangesAsync(cancellationToken);
            return Results.NoContent();
        }).RequireAccess(PortalAction.Campaigns, AccessLevel.Write);
    }

    /// <summary>Le spot d'une campagne encore visible, avec son son.</summary>
    private static async Task<(Spot Spot, AudioAsset Asset)?> FindAsync(
        PortalDbContext db, Guid campaignId, Guid spotId, CancellationToken cancellationToken)
    {
        if (!await db.Campaigns.AnyAsync(c => c.Id == campaignId, cancellationToken)
            || await db.Spots.SingleOrDefaultAsync(
                s => s.Id == spotId && s.CampaignId == campaignId, cancellationToken) is not { } spot
            || await db.AudioAssets.SingleOrDefaultAsync(a => a.Id == spot.AudioAssetId, cancellationToken)
                is not { } asset)
        {
            return null;
        }

        return (spot, asset);
    }

    private static async Task<List<CampaignSummary>> SummariesAsync(
        PortalDbContext db, TimeProvider time, IReadOnlyList<Campaign> campaigns,
        CancellationToken cancellationToken)
    {
        var today = (await SegmentEndpoints.ClockAsync(db, time, cancellationToken)).Today;
        var ids = campaigns.Select(c => c.Id).ToList();
        var advertiserIds = campaigns.Select(c => c.AdvertiserId).Distinct().ToList();
        var advertisers = await db.Advertisers.Where(a => advertiserIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, a => a.Name, cancellationToken);
        var spots = (await db.Spots.Where(s => ids.Contains(s.CampaignId))
                .Select(s => new { s.CampaignId, s.Status })
                .ToListAsync(cancellationToken))
            .ToLookup(s => s.CampaignId, s => s.Status);
        return [.. campaigns.Select(c => new CampaignSummary(
            c.Id,
            c.AdvertiserId,
            advertisers[c.AdvertiserId],
            c.Name,
            c.StartDate,
            c.EndDate,
            c.PlannedAirings,
            c.Priority,
            c.Status,
            CampaignRules.PhaseOf(c.Status, c.StartDate, c.EndDate, today),
            spots[c.Id].Count(s => s == SpotStatus.Pending),
            spots[c.Id].Count(s => s == SpotStatus.Approved)))];
    }

    private static SpotView View(Spot spot, AudioAsset asset, SignedInUser user) => new(
        spot.Id,
        asset.Id,
        asset.Title,
        asset.Status,
        asset.Rejection,
        asset.DurationMs,
        spot.Weight,
        spot.ValidFrom,
        spot.ValidUntil,
        spot.Status,
        spot.RejectionReason,
        asset.CurrentVersionId,
        [.. asset.Versions.Select(AudioEndpoints.View)],
        asset.Status == AudioStatus.Ready && asset.Versions.Find(v => v.Id == asset.CurrentVersionId) is { } current
            ? AudioCorrection.Warnings(current, null)
            : [],
        CanApprove(user, spot.SubmittedById, asset.OwnerId!.Value),
        asset.EditStatus);

    /// <summary>Personne ne valide sa propre saisie, admin excepté (SECURITY.md).</summary>
    private static bool CanApprove(SignedInUser user, params Guid[] authors) =>
        user.Rights.Allows(PortalAction.ApproveCampaigns, AccessLevel.Write)
        && (user.Rights.IsAdmin || !authors.Contains(user.UserId));

    private static void Invalidate(Campaign campaign, Guid userId)
    {
        campaign.Revision++;
        campaign.Status = CampaignStatus.Draft;
        campaign.SubmittedById = userId;
        campaign.ApprovedById = null;
    }

    private static Task<string> SectorAsync(PortalDbContext db, Guid advertiserId, CancellationToken cancellationToken) =>
        db.Advertisers.Where(a => a.Id == advertiserId).Select(a => a.Sector).SingleAsync(cancellationToken);

    private static IReadOnlyList<DayWindow> DayWindows(IEnumerable<CampaignWindow> windows) =>
        [.. windows.Select(w => new DayWindow(w.Days, w.Start, w.End))];

    private static async Task NotifyResetAsync(
        PortalDbContext db, AdNotifications notifications, IReadOnlyList<Spot> spots,
        CancellationToken cancellationToken)
    {
        foreach (var spot in spots)
        {
            var asset = await db.AudioAssets.SingleAsync(a => a.Id == spot.AudioAssetId, cancellationToken);
            await notifications.SpotSubmittedAsync(spot, asset, cancellationToken);
        }
    }

    internal static void Resubmit(Spot spot, Guid userId)
    {
        spot.Status = SpotStatus.Pending;
        spot.ApprovedVersionId = null;
        spot.DecidedById = null;
        spot.DecidedAt = null;
        spot.RejectionReason = null;
        spot.SubmittedById = userId;
    }

    /// <summary>Enregistre et prévient ensemble : tout ou rien.</summary>
    private static async Task<IResult> SaveAsync(
        PortalDbContext db, Func<Task> then, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(AdErrors.CampaignChanged);
        }

        await then();
        await transaction.CommitAsync(cancellationToken);
        return Results.NoContent();
    }

    /// <summary>Deux écritures en même temps sur une campagne : la seconde relit.</summary>
    private static async Task<IResult> SaveAsync(PortalDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Results.NoContent();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(AdErrors.CampaignChanged);
        }
    }

    private static List<CampaignWindow> Windows(Guid campaignId, WindowView[] windows) =>
        [.. windows.Select(w => new CampaignWindow
        {
            CampaignId = campaignId,
            Days = Core.Segments.SegmentSlot.Mask(w.Days),
            Start = w.Start,
            End = w.End,
            Weight = w.Weight,
        })];

    private static IEnumerable<(TimeOnly, TimeOnly, int, int)> Keys(IEnumerable<CampaignWindow> windows) =>
        windows.Select(w => (w.Start, w.End, w.Days, w.Weight)).Order();

    private static WindowView View(CampaignWindow window) => new(
        [.. Enum.GetValues<DayOfWeek>().Where(day => (window.Days & (1 << (int)day)) != 0)],
        window.Start,
        window.End,
        window.Weight);

    private static object Snapshot(Campaign c) => new
    {
        c.Name,
        c.AdvertiserId,
        c.StartDate,
        c.EndDate,
        c.PlannedAirings,
        c.Priority,
        c.ExternalRef,
        c.Status,
    };

    private static AdvertiserSnapshot Snapshot(Advertiser a) => new(a.Name, a.Sector, a.Contact, a.ExternalRef);

    private sealed record AdvertiserSnapshot(string Name, string Sector, string? Contact, string? ExternalRef);

    private static bool IsValid(AdvertiserRequest request) =>
        request.Name?.Trim().Length is > 0 and <= CampaignRules.MaxNameLength
        && AdSector.All.Contains(request.Sector)
        && !(request.Contact?.Length > CampaignRules.MaxContactLength)
        && !(request.ExternalRef?.Length > CampaignRules.MaxExternalRefLength);

    private static bool IsValid(CampaignRequest request) =>
        request.Name?.Trim().Length is > 0 and <= CampaignRules.MaxNameLength
        && CampaignRules.IsValidPeriod(request.StartDate, request.EndDate)
        && request.PlannedAirings is >= 1 and <= CampaignRules.MaxAirings
        && request.Priority is >= 1 and <= CampaignRules.MaxPriority
        && request.Windows is { Length: >= 1 and <= CampaignRules.MaxWindows }
        && request.Windows.All(w => w?.Days is { Length: > 0 } days && days.All(Enum.IsDefined)
            && CampaignRules.IsValidWindow(Core.Segments.SegmentSlot.Mask(days), w.Start, w.End, w.Weight))
        && !(request.ExternalRef?.Length > CampaignRules.MaxExternalRefLength);

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static IResult Invalid() => ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest);

    private static IResult NotFound() => ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound);

    private static IResult Conflict(string code) => ApiErrors.Problem(StatusCodes.Status409Conflict, code);
}
