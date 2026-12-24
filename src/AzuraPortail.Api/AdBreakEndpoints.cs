using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Audit;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Ads;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.Audit;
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
        bool InUse);

    public sealed record ForbiddenView(DayOfWeek[] Days, TimeOnly Start, TimeOnly End);

    public sealed record RuleRequest(ForbiddenView[] Windows, string? Mention = null);

    public sealed record RuleView(
        string Sector,
        IReadOnlyList<ForbiddenView> Windows,
        string? Mention,
        bool NeedsConfirmation,
        DateTimeOffset? ConfirmedAt,
        string? ConfirmedBy);

    private static void MapAdBreaks(RouteGroupBuilder screens)
    {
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
                used.Contains(a.Id)));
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
            var resubmitted = new List<(Spot Spot, AudioAsset Asset)>();
            if (mentionChanged && mention is not null)
            {
                var userId = context.Features.GetRequiredFeature<SignedInUser>().UserId;
                var spots = await db.Spots
                    .Where(s => s.Status == SpotStatus.Approved && db.Campaigns.Any(c => c.Id == s.CampaignId
                        && c.Status != CampaignStatus.Cancelled
                        && db.Advertisers.Any(a => a.Id == c.AdvertiserId && a.Sector == sector)))
                    .ToListAsync(cancellationToken);
                foreach (var spot in spots)
                {
                    Resubmit(spot, userId);
                    resubmitted.Add((spot, await db.AudioAssets.SingleAsync(
                        a => a.Id == spot.AudioAssetId, cancellationToken)));
                }
            }

            await db.SaveChangesAsync(cancellationToken);
            foreach (var (spot, asset) in resubmitted)
            {
                await notifications.SpotSubmittedAsync(spot, asset, cancellationToken);
            }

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
