using System.Text.Json;
using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Ads;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Api;

/// <summary>Écrans types et jingles (PUB-03), règles par secteur (PUB-05).</summary>
public static partial class AdEndpoints
{
    public sealed record AdBreakRequest(
        string Name,
        DayOfWeek[] Days,
        TimeOnly Time,
        string Mode,
        int ToleranceMinutes,
        int MaxSeconds,
        Guid OpeningJingleId,
        Guid ClosingJingleId,
        bool IsActive = true);

    public sealed record AdBreakView(
        Guid Id,
        string Name,
        DayOfWeek[] Days,
        TimeOnly Time,
        string Mode,
        int ToleranceMinutes,
        int MaxSeconds,
        Guid OpeningJingleId,
        Guid ClosingJingleId,
        bool IsActive);

    public sealed record JingleView(
        Guid Id,
        string Title,
        string Status,
        string? Rejection,
        int? DurationMs,
        Guid? VersionId,
        IReadOnlyList<AudioEndpoints.VersionView> Versions,
        IReadOnlyList<string> Warnings,
        bool InUse,
        string? EditStatus);

    public sealed record ForbiddenView(DayOfWeek[] Days, TimeOnly Start, TimeOnly End);

    public sealed record RuleRequest(ForbiddenView[] Windows, string? Mention = null);

    public sealed record RuleView(
        string Sector,
        IReadOnlyList<ForbiddenView> Windows,
        string? Mention,
        bool NeedsConfirmation,
        DateTimeOffset? ConfirmedAt,
        string? ConfirmedBy);

    public sealed record ManualSpotRequest(Guid SpotId);

    public sealed record PlacedSpotView(
        Guid CampaignId, string Campaign, string Advertiser, string Spot, int DurationMs, string Status,
        bool IsMakeGood,
        bool IsManual);

    /// <summary>
    /// <paramref name="DueAt"/> : à l'heure de la station. <paramref name="FilledMs"/> : jingles compris, 0 si l'écran est vide, donc pas diffusé.
    /// <paramref name="Issue"/> : pourquoi il ne peut rien recevoir.
    /// </summary>
    public sealed record PlannedBreakView(
        Guid Id,
        string Name,
        DateTimeOffset DueAt,
        string Mode,
        int MaxSeconds,
        int FilledMs,
        string? Issue,
        bool IsFrozen,
        IReadOnlyList<PlacedSpotView> Spots);

    /// <summary><paramref name="Until"/> : dernier jour placé. <paramref name="IsPending"/> : un calcul est en attente.</summary>
    public sealed record AdPlanView(
        DateOnly Date, DateOnly Until, bool IsPending, IReadOnlyList<PlannedBreakView> Breaks);

    /// <summary>
    /// Bilan de la campagne. <paramref name="Awaiting"/> : l'heure de l'écran est passée, la preuve n'est pas encore
    /// là. <paramref name="Missed"/> : manqués ou trop courts, pas encore
    /// rattrapés, dont <paramref name="Rescheduled"/> déjà replacés. <paramref name="Missing"/> : sans place au dernier
    /// calcul. <paramref name="Reasons"/> : écrans refusés, par motif.
    /// </summary>
    public sealed record PlacementView(
        int Aired,
        int Missed,
        int MadeGood,
        int Rescheduled,
        int Awaiting,
        int Upcoming,
        int Missing,
        IReadOnlyDictionary<string, int> Reasons,
        DateOnly Until,
        bool IsPending);

    private static void MapAdBreaks(RouteGroupBuilder screens)
    {
        screens.MapGet("/plan", async (
            DateOnly? date, PortalDbContext db, TimeProvider time, CancellationToken cancellationToken) =>
        {
            var clock = await SegmentEndpoints.ClockAsync(db, time, cancellationToken);
            return await PlanAsync(db, clock, date ?? clock.Today, cancellationToken);
        }).RequireAccess(PortalAction.AdBreaks, AccessLevel.Read);

        screens.MapGet("/occurrences/{id:guid}/candidates", async (
            Guid id, ManualPlacements placements, CancellationToken cancellationToken) =>
        {
            var (outcome, candidates) = await placements.CandidatesAsync(id, cancellationToken);
            return outcome is null ? Results.Ok(candidates) : Refused(outcome);
        }).RequireAccess(PortalAction.AdBreaks, AccessLevel.Write);

        screens.MapPost("/occurrences/{id:guid}/spots", async (
            Guid id,
            ManualSpotRequest request,
            ManualPlacements placements,
            CancellationToken cancellationToken) =>
            await placements.AddAsync(id, request.SpotId, cancellationToken) is { } refusal
                ? Refused(refusal)
                : Results.NoContent())
            .RequireAccess(PortalAction.AdBreaks, AccessLevel.Write);

        screens.MapDelete("/occurrences/{id:guid}/spots/{campaignId:guid}", async (
            Guid id, Guid campaignId, ManualPlacements placements, CancellationToken cancellationToken) =>
            await placements.RemoveAsync(id, campaignId, cancellationToken) is { } refusal
                ? Refused(refusal)
                : Results.NoContent())
            .RequireAccess(PortalAction.AdBreaks, AccessLevel.Write);

        screens.MapGet("", async (PortalDbContext db, CancellationToken cancellationToken) =>
            (await db.AdBreakTemplates.AsNoTracking().OrderBy(t => t.Time).ThenBy(t => t.Name).ThenBy(t => t.Id)
                .ToListAsync(cancellationToken))
            .Select(View))
            .RequireAccess(PortalAction.AdBreaks, AccessLevel.Read);

        screens.MapPost("", async (
            AdBreakRequest request, PortalDbContext db, AuditLog audit, CancellationToken cancellationToken) =>
        {
            if (!IsValid(request) || await db.FirstStationIdAsync(cancellationToken) is not { } stationId)
            {
                return Invalid();
            }

            var screen = new AdBreakTemplate
            {
                StationId = stationId,
                Name = request.Name.Trim(),
                Days = Core.Segments.SegmentSlot.Mask(request.Days),
                Time = request.Time,
                Mode = request.Mode,
                ToleranceMinutes = request.ToleranceMinutes,
                MaxSeconds = request.MaxSeconds,
                OpeningJingleId = request.OpeningJingleId,
                ClosingJingleId = request.ClosingJingleId,
                IsActive = request.IsActive,
            };
            await using var transaction = await LockScreensAsync(db, cancellationToken);
            if (await CheckAsync(db, screen, cancellationToken) is { } refused)
            {
                return refused;
            }

            db.AdBreakTemplates.Add(screen);
            audit.Add(stationId, AuditActions.AdBreakCreated, "ad_break", screen.Id, screen.Name, after: View(screen));
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Results.Json(new { id = screen.Id }, statusCode: StatusCodes.Status201Created);
        }).RequireAccess(PortalAction.AdBreaks, AccessLevel.Write);

        screens.MapPut("/{id:guid}", async (
            Guid id,
            AdBreakRequest request,
            PortalDbContext db,
            AuditLog audit,
            CancellationToken cancellationToken) =>
        {
            if (!IsValid(request))
            {
                return Invalid();
            }

            await using var transaction = await LockScreensAsync(db, cancellationToken);
            if (await db.AdBreakTemplates.SingleOrDefaultAsync(t => t.Id == id, cancellationToken) is not { } screen)
            {
                return NotFound();
            }

            var before = View(screen);
            screen.Name = request.Name.Trim();
            screen.Days = Core.Segments.SegmentSlot.Mask(request.Days);
            screen.Time = request.Time;
            screen.Mode = request.Mode;
            screen.ToleranceMinutes = request.ToleranceMinutes;
            screen.MaxSeconds = request.MaxSeconds;
            screen.OpeningJingleId = request.OpeningJingleId;
            screen.ClosingJingleId = request.ClosingJingleId;
            screen.IsActive = request.IsActive;
            if (!db.ChangeTracker.HasChanges())
            {
                return Results.NoContent();
            }

            if (await CheckAsync(db, screen, cancellationToken) is { } refused)
            {
                return refused;
            }

            audit.Add(screen.StationId, AuditActions.AdBreakUpdated, "ad_break", screen.Id, screen.Name,
                before, View(screen));
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Results.NoContent();
        }).RequireAccess(PortalAction.AdBreaks, AccessLevel.Write);

        screens.MapDelete("/{id:guid}", async (
            Guid id,
            PortalDbContext db,
            AuditLog audit,
            TimeProvider time,
            CancellationToken cancellationToken) =>
        {
            if (await db.AdBreakTemplates.SingleOrDefaultAsync(t => t.Id == id, cancellationToken) is not { } screen)
            {
                return NotFound();
            }

            screen.DeletedAt = time.GetUtcNow();
            audit.Add(screen.StationId, AuditActions.AdBreakDeleted, "ad_break", screen.Id, screen.Name,
                before: View(screen));
            await db.SaveChangesAsync(cancellationToken);
            return Results.NoContent();
        }).RequireAccess(PortalAction.AdBreaks, AccessLevel.Write);
    }

    private static IResult Refused(string outcome) => outcome switch
    {
        ManualPlacements.Unknown => NotFound(),
        ManualPlacements.Frozen => Conflict(ApiErrors.AdBreakFrozen),
        _ => Conflict("placement_" + outcome),
    };

    private static async Task<AdPlanView> PlanAsync(
        PortalDbContext db, StationClock clock, DateOnly date, CancellationToken cancellationToken)
    {
        var breaks = await db.AdBreaks.AsNoTracking().Include(b => b.Placements)
            .Where(b => b.Date == date).OrderBy(b => b.DueAt).ThenBy(b => b.Name).ThenBy(b => b.Id)
            .ToListAsync(cancellationToken);
        var spotIds = breaks.SelectMany(b => b.Placements).Select(p => p.SpotId).Distinct().ToList();
        // Le passé garde ses noms, même après une mise à la corbeille.
        var spots = await db.Spots.IgnoreQueryFilters().Where(s => spotIds.Contains(s.Id))
            .Join(db.AudioAssets.IgnoreQueryFilters(), s => s.AudioAssetId, a => a.Id,
                (s, a) => new { s.Id, s.CampaignId, a.Title })
            .Join(db.Campaigns.IgnoreQueryFilters(), s => s.CampaignId, c => c.Id,
                (s, c) => new { s.Id, s.Title, Campaign = c.Name, c.AdvertiserId })
            .Join(db.Advertisers.IgnoreQueryFilters(), s => s.AdvertiserId, a => a.Id,
                (s, a) => new { s.Id, s.Title, s.Campaign, Advertiser = a.Name })
            .ToDictionaryAsync(s => s.Id, cancellationToken);
        var jingleIds = breaks.SelectMany(b => new[] { b.OpeningJingleId, b.ClosingJingleId }).Distinct().ToList();
        var jingles = await db.AudioAssets.IgnoreQueryFilters().Where(a => jingleIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, a => a.DurationMs ?? 0, cancellationToken);

        var now = clock.UtcNow;
        return new(date, LastPlacedDay(clock), await IsPlacingAsync(db, cancellationToken),
        [
            .. breaks.Select(b =>
            {
                var kept = b.Placements
                    .Where(p => p.Status is not (AdPlacementStatus.Cancelled or AdPlacementStatus.Excluded)).ToList();
                return new PlannedBreakView(
                    b.Id,
                    b.Name,
                    clock.ToLocal(b.DueAt),
                    b.Mode,
                    b.MaxSeconds,
                    kept.Count == 0
                        ? 0
                        : kept.Sum(p => p.DurationMs) + jingles[b.OpeningJingleId] + jingles[b.ClosingJingleId],
                    b.Issue,
                    b.DueAt < now + PlacementEngine.Freeze,
                    [
                        .. b.Placements.OrderBy(p => p.Position).Select(p => new PlacedSpotView(
                            p.CampaignId, spots[p.SpotId].Campaign, spots[p.SpotId].Advertiser, spots[p.SpotId].Title,
                            p.DurationMs, p.Status, p.MakesGoodId is not null, p.ManualAt is not null)),
                    ]);
            }),
        ]);
    }

    private static async Task<PlacementView> PlacementOfAsync(
        PortalDbContext db, StationClock clock, Guid campaignId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var planned = db.AdPlacements
            .Where(p => p.CampaignId == campaignId && p.Status == AdPlacementStatus.Planned)
            .Join(db.AdBreaks, p => p.AdBreakId, b => b.Id, (_, b) => b.DueAt);
        var shortfall = await db.AdShortfalls.AsNoTracking()
            .SingleOrDefaultAsync(s => s.CampaignId == campaignId, cancellationToken);
        var statuses = await db.AdPlacements.Where(p => p.CampaignId == campaignId)
            .GroupBy(p => p.Status).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
        return new(
            statuses.GetValueOrDefault(AdPlacementStatus.Aired),
            statuses.GetValueOrDefault(AdPlacementStatus.Missed),
            statuses.GetValueOrDefault(AdPlacementStatus.MadeGood),
            await db.AdPlacements.CountAsync(
                p => p.CampaignId == campaignId && p.Status == AdPlacementStatus.Planned && p.MakesGoodId != null,
                cancellationToken),
            await planned.CountAsync(due => due <= now, cancellationToken),
            await planned.CountAsync(due => due > now, cancellationToken),
            shortfall?.Missing ?? 0,
            shortfall is null ? new Dictionary<string, int>()
                : JsonSerializer.Deserialize<Dictionary<string, int>>(shortfall.Reasons)!,
            LastPlacedDay(clock),
            await IsPlacingAsync(db, cancellationToken));
    }

    private static DateOnly LastPlacedDay(StationClock clock) =>
        clock.Today.AddDays(PlacementEngine.HorizonDays - 1);

    private static Task<bool> IsPlacingAsync(PortalDbContext db, CancellationToken cancellationToken) =>
        db.Jobs.AnyAsync(j => j.Type == PlaceAds.Type
            && (j.Status == JobStatus.Pending || j.Status == JobStatus.Running), cancellationToken);

    private static void MapJingles(RouteGroupBuilder jingles)
    {
        jingles.MapGet("", async (PortalDbContext db, CancellationToken cancellationToken) =>
        {
            var all = await db.AudioAssets.AsNoTracking()
                .Where(a => a.Kind == AudioKind.Jingle && a.ShowId == null)
                .OrderBy(a => a.Title).ThenBy(a => a.Id)
                .Take(MaxListed)
                .Include(a => a.Versions.OrderBy(v => v.Number))
                .ToListAsync(cancellationToken);
            var used = (await db.AdBreakTemplates.Select(t => new { t.OpeningJingleId, t.ClosingJingleId })
                    .ToListAsync(cancellationToken))
                .SelectMany(t => new[] { t.OpeningJingleId, t.ClosingJingleId }).ToHashSet();
            return all.Select(a => new JingleView(
                a.Id,
                a.Title,
                a.Status,
                a.Rejection,
                a.DurationMs,
                a.CurrentVersionId,
                [.. a.Versions.Select(AudioEndpoints.View)],
                a.Status == AudioStatus.Ready && a.Versions.Find(v => v.Id == a.CurrentVersionId) is { } current
                    ? AudioCorrection.Warnings(current, null)
                    : [],
                used.Contains(a.Id),
                a.EditStatus));
        }).RequireAccess(PortalAction.AdBreaks, AccessLevel.Read);

        jingles.MapGet("/{id:guid}/preview", async (
            Guid id,
            Guid? version,
            HttpContext context,
            PortalDbContext db,
            AudioStorage storage,
            CancellationToken cancellationToken) =>
        {
            if (await JingleAsync(db, id, cancellationToken) is not { Status: AudioStatus.Ready } asset)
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
        }).RequireAccess(PortalAction.AdBreaks, AccessLevel.Read);

        // Avant ou après correction : l'original reste disponible.
        jingles.MapPut("/{id:guid}/version", async (
            Guid id,
            SpotVersionRequest request,
            PortalDbContext db,
            AuditLog audit,
            CancellationToken cancellationToken) =>
        {
            if (await JingleAsync(db, id, cancellationToken) is not { Status: AudioStatus.Ready } asset
                || await db.AudioVersions.SingleOrDefaultAsync(
                    v => v.AssetId == asset.Id && v.Id == request.VersionId, cancellationToken) is not { } chosen)
            {
                return NotFound();
            }

            if (chosen.Id != asset.CurrentVersionId)
            {
                asset.Retain(chosen);
                audit.Add(asset.StationId, AuditActions.AudioVersionChosen, "audio", asset.Id, asset.Title,
                    after: new { chosen.Number, chosen.Origin });
                await db.SaveChangesAsync(cancellationToken);
            }

            return Results.NoContent();
        }).RequireAccess(PortalAction.AdBreaks, AccessLevel.Write);

        jingles.MapGet("/{id:guid}/peaks", async (
            Guid id, HttpContext context, PortalDbContext db, AudioEdits edits,
            CancellationToken cancellationToken) =>
            await JingleAsync(db, id, cancellationToken) is { Status: AudioStatus.Ready } asset
                ? await AudioEndpoints.PeaksAsync(asset, context, edits, cancellationToken)
                : NotFound()).RequireAccess(PortalAction.AdBreaks, AccessLevel.Write);

        jingles.MapPost("/{id:guid}/edit", async (
            Guid id, AudioEdit request, PortalDbContext db, AudioEdits edits, CancellationToken cancellationToken) =>
            await JingleAsync(db, id, cancellationToken) is { } asset
                ? await AudioEndpoints.EditAsync(asset, request, edits, cancellationToken)
                : NotFound()).RequireAccess(PortalAction.AdBreaks, AccessLevel.Write);

        jingles.MapDelete("/{id:guid}", async (
            Guid id, PortalDbContext db, AudioUploads service, CancellationToken cancellationToken) =>
        {
            await using var transaction = await LockScreensAsync(db, cancellationToken);
            if (await JingleAsync(db, id, cancellationToken) is not { } asset)
            {
                return NotFound();
            }

            if (await db.AdBreakTemplates.AnyAsync(
                t => t.OpeningJingleId == id || t.ClosingJingleId == id, cancellationToken))
            {
                return Conflict(AdErrors.JingleInUse);
            }

            await service.DeleteAsync(asset, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Results.NoContent();
        }).RequireAccess(PortalAction.AdBreaks, AccessLevel.Write);
    }

    private static void MapRules(RouteGroupBuilder rules)
    {
        rules.MapGet("", async (PortalDbContext db, AdRuleBook book, CancellationToken cancellationToken) =>
        {
            var all = await book.AllAsync(cancellationToken);
            var ids = all.Select(r => r.ConfirmedById).OfType<Guid>().Distinct().ToList();
            var names = await db.Users.IgnoreQueryFilters().Where(u => ids.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.Name, cancellationToken);
            return all.Select(r => new RuleView(
                r.Sector,
                [.. r.Forbidden.Select(w => new ForbiddenView(DaysOf(w.Days), w.Start, w.End))],
                r.Mention,
                r.NeedsConfirmation,
                r.ConfirmedAt,
                r.ConfirmedById is { } by ? names.GetValueOrDefault(by) : null));
        }).RequireAccess(PortalAction.AdBreaks, AccessLevel.Read);

        rules.MapPut("/{sector}", async (
            string sector,
            RuleRequest request,
            HttpContext context,
            PortalDbContext db,
            AdRuleBook book,
            AdNotifications notifications,
            AuditLog audit,
            CancellationToken cancellationToken) =>
        {
            var mention = Clean(request.Mention);
            if (!AdSector.All.Contains(sector)
                || request.Windows is not { Length: <= AdBreakRules.MaxForbiddenWindows }
                || mention?.Length > AdBreakRules.MaxMentionLength
                || !request.Windows.All(w => w?.Days is { Length: > 0 } days && days.All(Enum.IsDefined)
                    && CampaignRules.IsValidWindow(Core.Segments.SegmentSlot.Mask(days), w.Start, w.End, 1))
                || await db.FirstStationIdAsync(cancellationToken) is not { } stationId)
            {
                return Invalid();
            }

            var current = await book.OfAsync(sector, cancellationToken);
            var wanted = request.Windows
                .Select(w => new DayWindow(Core.Segments.SegmentSlot.Mask(w.Days), w.Start, w.End)).ToList();
            var mentionChanged = current.Mention != mention;
            if (!mentionChanged && Keys(current.Forbidden).SequenceEqual(Keys(wanted)))
            {
                return Results.NoContent();
            }

            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var rule = await db.AdSectorRules.Include(r => r.Windows)
                .SingleOrDefaultAsync(r => r.Sector == sector, cancellationToken);
            if (rule is null)
            {
                rule = new AdSectorRule { StationId = stationId, Sector = sector };
                db.AdSectorRules.Add(rule);
            }

            // Toute modification est à confirmer de nouveau.
            rule.Mention = mention;
            rule.ConfirmedById = null;
            rule.ConfirmedAt = null;
            db.AdForbiddenWindows.RemoveRange(rule.Windows);
            db.AdForbiddenWindows.AddRange(wanted.Select(w => new AdForbiddenWindow
            {
                RuleId = rule.Id,
                Days = w.Days,
                Start = w.Start,
                End = w.End,
            }));
            audit.Add(stationId, AuditActions.AdRuleUpdated, "ad_rule", rule.Id, sector,
                Snapshot(current.Forbidden, current.Mention), Snapshot(wanted, mention));

            // Nouvelle mention : les spots déjà validés du secteur ne l'ont pas forcément.
            var reset = new List<Spot>();
            if (mentionChanged && mention is not null)
            {
                var userId = context.Features.GetRequiredFeature<SignedInUser>().UserId;
                reset = await db.Spots
                    .Where(s => s.Status == SpotStatus.Approved && db.Campaigns.Any(c => c.Id == s.CampaignId
                        && c.Status != CampaignStatus.Cancelled && c.Status != CampaignStatus.Closed
                        && db.Advertisers.Any(a => a.Id == c.AdvertiserId && a.Sector == sector)))
                    .ToListAsync(cancellationToken);
                reset.ForEach(spot => Resubmit(spot, userId));
            }

            await db.SaveChangesAsync(cancellationToken);
            await NotifyResetAsync(db, notifications, reset, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Results.NoContent();
        }).RequireAccess(PortalAction.ManageSettings, AccessLevel.Write).RequireRecentCode();

        rules.MapPost("/{sector}/confirm", async (
            string sector,
            HttpContext context,
            PortalDbContext db,
            AdRuleBook book,
            AuditLog audit,
            TimeProvider time,
            CancellationToken cancellationToken) =>
        {
            if (!AdSector.All.Contains(sector)
                || await db.FirstStationIdAsync(cancellationToken) is not { } stationId)
            {
                return Invalid();
            }

            var current = await book.OfAsync(sector, cancellationToken);
            if (!current.NeedsConfirmation)
            {
                return Results.NoContent();
            }

            var rule = await db.AdSectorRules.SingleOrDefaultAsync(r => r.Sector == sector, cancellationToken);
            if (rule is null)
            {
                rule = new AdSectorRule { StationId = stationId, Sector = sector, Mention = current.Mention };
                db.AdSectorRules.Add(rule);
                db.AdForbiddenWindows.AddRange(current.Forbidden.Select(w => new AdForbiddenWindow
                {
                    RuleId = rule.Id,
                    Days = w.Days,
                    Start = w.Start,
                    End = w.End,
                }));
            }

            rule.ConfirmedById = context.Features.GetRequiredFeature<SignedInUser>().UserId;
            rule.ConfirmedAt = time.GetUtcNow();
            audit.Add(stationId, AuditActions.AdRuleConfirmed, "ad_rule", rule.Id, sector,
                after: Snapshot(current.Forbidden, current.Mention));
            await db.SaveChangesAsync(cancellationToken);
            return Results.NoContent();
        }).RequireAccess(PortalAction.ManageSettings, AccessLevel.Write).RequireRecentCode();
    }

    /// <summary>Une seule écriture d'écran à la fois : le chevauchement se juge sur des écrans stables.</summary>
    private static async Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> LockScreensAsync(
        PortalDbContext db, CancellationToken cancellationToken)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtext('ad_break_template'))", cancellationToken);
        return transaction;
    }

    /// <summary>Les deux jingles sont des jingles prêts, et aucun écran actif ne chevauche celui-ci.</summary>
    private static async Task<IResult?> CheckAsync(
        PortalDbContext db, AdBreakTemplate screen, CancellationToken cancellationToken)
    {
        Guid[] jingles = [.. new[] { screen.OpeningJingleId, screen.ClosingJingleId }.Distinct()];
        var durations = await db.AudioAssets
            .Where(a => jingles.Contains(a.Id) && a.Kind == AudioKind.Jingle && a.ShowId == null
                && a.Status == AudioStatus.Ready && a.DurationMs != null)
            .ToDictionaryAsync(a => a.Id, a => a.DurationMs!.Value, cancellationToken);
        // Les jingles doivent laisser de la place à un spot.
        if (durations.Count != jingles.Length
            || durations.GetValueOrDefault(screen.OpeningJingleId) + durations.GetValueOrDefault(screen.ClosingJingleId)
                >= screen.MaxSeconds * 1000)
        {
            return Conflict(AdErrors.AdBreakJingle);
        }

        if (!screen.IsActive)
        {
            return null;
        }

        var others = await db.AdBreakTemplates.AsNoTracking().Where(t => t.IsActive && t.Id != screen.Id)
            .ToListAsync(cancellationToken);
        return others.Any(o => AdBreakRules.Overlap(
            screen.Days, screen.Time, screen.MaxSeconds, o.Days, o.Time, o.MaxSeconds))
            ? Conflict(AdErrors.AdBreakOverlap)
            : null;
    }

    private static Task<AudioAsset?> JingleAsync(PortalDbContext db, Guid id, CancellationToken cancellationToken) =>
        db.AudioAssets.SingleOrDefaultAsync(
            a => a.Id == id && a.Kind == AudioKind.Jingle && a.ShowId == null, cancellationToken);

    private static bool IsValid(AdBreakRequest request) =>
        request.Name?.Trim().Length is > 0 and <= AdBreakRules.MaxNameLength
        && request.Days is { Length: > 0 } days && days.All(Enum.IsDefined)
        && AdBreakRules.IsValid(
            Core.Segments.SegmentSlot.Mask(days), request.Time, request.Mode, request.ToleranceMinutes,
            request.MaxSeconds);

    private static DayOfWeek[] DaysOf(int mask) =>
        [.. Enum.GetValues<DayOfWeek>().Where(day => (mask & (1 << (int)day)) != 0)];

    private static AdBreakView View(AdBreakTemplate t) => new(
        t.Id, t.Name, DaysOf(t.Days), t.Time, t.Mode, t.ToleranceMinutes, t.MaxSeconds, t.OpeningJingleId,
        t.ClosingJingleId, t.IsActive);

    private static IEnumerable<(TimeOnly, TimeOnly, int)> Keys(IEnumerable<DayWindow> windows) =>
        windows.Select(w => (w.Start, w.End, w.Days)).Order();

    private static object Snapshot(IReadOnlyList<DayWindow> windows, string? mention) => new
    {
        Windows = windows.Select(w => new ForbiddenView(DaysOf(w.Days), w.Start, w.End)).ToList(),
        Mention = mention,
    };
}
