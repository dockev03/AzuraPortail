using System.Text.Json;
using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Montage;
using AzuraPortail.Core.Playout;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Montage;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using AzuraPortail.Infrastructure.Recordings;
using AzuraPortail.Infrastructure.Segments;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Api;

public static class AudioEndpoints
{
    public const string ChunkHashHeader = "X-Chunk-SHA256";

    private const int MaxListed = 200;

    /// <summary>
    /// Un son d'émission (<paramref name="ShowId"/>), un spot (<paramref name="CampaignId"/>), un jingle de station ou
    /// le rendu d'un montage (<paramref name="MontageTaskId"/>).
    /// </summary>
    public sealed record StartRequest(
        string FileName, long Size, string Fingerprint, Guid? ShowId = null, Guid? CampaignId = null,
        bool Jingle = false, bool Recording = false, Guid? MontageTaskId = null, Guid? RecordingPartId = null);

    public sealed record UploadView(Guid Id, long Size, long Received, int ChunkSize);

    public sealed record SoundView(
        Guid Id,
        Guid? ShowId,
        string Title,
        string Owner,
        string Status,
        string? Rejection,
        int? DurationMs,
        DateTimeOffset CreatedAt,
        Guid? VersionId,
        IReadOnlyList<VersionView> Versions,
        IReadOnlyList<string> Warnings,
        bool CanEdit,
        SegmentEndpoints.LocalTimeView? Expires,
        bool IsExpired,
        string? EditStatus);

    /// <summary>Une version écoutable. <paramref name="Origin"/> « correction » : celle du portail. <paramref name="Edit"/> : points d'une découpe.</summary>
    public sealed record VersionView(
        Guid Id,
        string Origin,
        int? DurationMs,
        double? Lufs,
        double? PeakDb,
        int? LeadingSilenceMs,
        int? TrailingSilenceMs,
        byte[]? Peaks,
        AudioEdit? Edit);

    public sealed record VersionRequest(Guid VersionId);

    /// <summary>Fin de validité en heure de la station. Sans date : le son ne périme pas.</summary>
    public sealed record ExpiryRequest(DateOnly? Date = null, TimeOnly? Time = null);

    public static void MapAudio(this IEndpointRouteBuilder routes)
    {
        MapUploads(routes.MapGroup("/api/uploads"));
        MapSounds(routes.MapGroup("/api/sounds"));
    }

    private static void MapUploads(RouteGroupBuilder uploads)
    {
        uploads.MapPost("", async (
            StartRequest request,
            HttpContext context,
            PortalDbContext db,
            AudioUploads service,
            RecordingService recordings,
            CancellationToken cancellationToken) =>
        {
            var user = context.Features.GetRequiredFeature<SignedInUser>();
            Guid stationId;
            // Seule une chronique s'enregistre au micro : un spot et un jingle arrivent en fichier.
            if (request.Recording && request.ShowId is null)
            {
                return ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest);
            }

            if (request.RecordingPartId is { } partId)
            {
                if (request is not { Jingle: false, Recording: false, ShowId: null, CampaignId: null, MontageTaskId: null })
                {
                    return ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest);
                }

                var (refused, station) = await recordings.CanUploadAsync(user.Rights, partId, cancellationToken);
                if (refused is not null)
                {
                    return RecordingEndpoints.ToProblem(refused);
                }

                stationId = station;
            }
            else if (request.MontageTaskId is { } taskId)
            {
                if (request is not { Jingle: false, Recording: false, ShowId: null, CampaignId: null })
                {
                    return ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest);
                }

                if (await MontageWorkAsync(taskId, user, db, cancellationToken) is not { } task)
                {
                    return NotFound();
                }

                stationId = task.StationId;
            }
            else if (request is { Jingle: true, ShowId: null, CampaignId: null })
            {
                if (!user.Rights.Allows(PortalAction.AdBreaks, AccessLevel.Write))
                {
                    return ApiErrors.Problem(StatusCodes.Status403Forbidden, ApiErrors.Forbidden);
                }

                if (await db.FirstStationIdAsync(cancellationToken) is not { } first)
                {
                    return NotFound();
                }

                stationId = first;
            }
            else if (request is { Jingle: false, ShowId: { } showId, CampaignId: null })
            {
                if (!user.Rights.CanSeeShow(showId)
                    || await db.Shows.AsNoTracking().SingleOrDefaultAsync(s => s.Id == showId, cancellationToken)
                        is not { } show)
                {
                    return NotFound();
                }

                if (!CanDeposit(user, show.Id))
                {
                    return ApiErrors.Problem(StatusCodes.Status403Forbidden, ApiErrors.Forbidden);
                }

                if (!show.IsActive)
                {
                    return ApiErrors.Problem(StatusCodes.Status409Conflict, ApiErrors.ShowInactive);
                }

                stationId = show.StationId;
            }
            else if (request is { Jingle: false, ShowId: null, CampaignId: { } campaignId })
            {
                if (!user.Rights.Allows(PortalAction.Campaigns, AccessLevel.Write))
                {
                    return ApiErrors.Problem(StatusCodes.Status403Forbidden, ApiErrors.Forbidden);
                }

                if (await db.Campaigns.AsNoTracking()
                        .SingleOrDefaultAsync(c => c.Id == campaignId, cancellationToken) is not { } campaign)
                {
                    return NotFound();
                }

                if (campaign.Status is CampaignStatus.Cancelled or CampaignStatus.Closed)
                {
                    return ApiErrors.Problem(StatusCodes.Status409Conflict, AdErrors.CampaignState);
                }

                stationId = campaign.StationId;
            }
            else
            {
                return ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest);
            }

            var (error, upload) = await service.StartAsync(
                stationId, new(user.UserId),
                new(
                    request.ShowId, request.CampaignId, request.Jingle, request.Recording, request.MontageTaskId,
                    request.RecordingPartId),
                request.FileName, request.Size, request.Fingerprint,
                cancellationToken);
            return error is null ? Results.Ok(View(upload!)) : ToProblem(error.Value);
        }).RequireActiveAccount();

        uploads.MapGet("/{id:guid}", async (
            Guid id, HttpContext context, PortalDbContext db, CancellationToken cancellationToken) =>
            await OwnUploadAsync(id, context, db, cancellationToken) is { } upload
                ? Results.Ok(View(upload))
                : NotFound()).RequireActiveAccount();

        // Le morceau est le corps de la requête, son empreinte dans un en-tête.
        uploads.MapPut("/{id:guid}", async (
            Guid id,
            long offset,
            HttpContext context,
            PortalDbContext db,
            AudioUploads service,
            CancellationToken cancellationToken) =>
        {
            if (await OwnUploadAsync(id, context, db, cancellationToken) is not { } upload)
            {
                return NotFound();
            }

            if (await RequestBody.ReadAsync(context.Request, AudioRules.ChunkBytes, cancellationToken)
                is not { } chunk)
            {
                return ToProblem(UploadError.TooLarge);
            }

            var (error, _) = await service.WriteAsync(
                upload, offset, chunk, context.Request.Headers[ChunkHashHeader].ToString(), cancellationToken);
            return error is null ? Results.Ok(View(upload)) : ToProblem(error.Value);
        }).RequireActiveAccount();

        uploads.MapPost("/{id:guid}/complete", async (
            Guid id,
            HttpContext context,
            PortalDbContext db,
            AudioUploads service,
            MontageService montage,
            RecordingService recordings,
            CancellationToken cancellationToken) =>
        {
            if (await OwnUploadAsync(id, context, db, cancellationToken) is not { } upload)
            {
                return NotFound();
            }

            if (upload.MontageTaskId is not null)
            {
                var (refused, assetId) = await montage.UploadedAsync(Actor(context), upload, cancellationToken);
                return refused is null
                    ? Results.Json(new { id = assetId }, statusCode: StatusCodes.Status201Created)
                    : MontageEndpoints.ToProblem(refused);
            }

            var rights = context.Features.GetRequiredFeature<SignedInUser>().Rights;

            // Gel ou créneau retiré pendant l'envoi : le dire, plutôt qu'un envoi « clos ».
            if (upload.RecordingPartId is { } target
                && (await recordings.CanUploadAsync(rights, target, cancellationToken)).Error is { } late)
            {
                return RecordingEndpoints.ToProblem(late);
            }

            var (error, asset) = await service.CompleteAsync(
                upload, cancellationToken,
                upload.RecordingPartId is { } partId
                    ? (sound, token) => recordings.AttachAsync(rights, partId, sound, token)
                    : null);
            return error is null
                ? Results.Json(new { id = asset!.Id }, statusCode: StatusCodes.Status201Created)
                : ToProblem(error.Value);
        }).RequireActiveAccount();

        uploads.MapDelete("/{id:guid}", async (
            Guid id,
            HttpContext context,
            PortalDbContext db,
            AudioUploads service,
            CancellationToken cancellationToken) =>
        {
            if (await OwnUploadAsync(id, context, db, cancellationToken) is not { } upload)
            {
                return NotFound();
            }

            await service.AbortAsync(upload, cancellationToken);
            return Results.NoContent();
        }).RequireActiveAccount();
    }

    private static void MapSounds(RouteGroupBuilder sounds)
    {
        sounds.MapGet("", async (
            HttpContext context, PortalDbContext db, TimeProvider time, CancellationToken cancellationToken) =>
        {
            var user = context.Features.GetRequiredFeature<SignedInUser>();
            var shows = await db.Shows.IgnoreQueryFilters().Select(s => s.Id).ToListAsync(cancellationToken);
            var others = shows.Where(id => CanSeeOthers(user, id)).ToList();
            var own = shows.Where(id => CanDeposit(user, id)).ToList();
            var assets = await db.AudioAssets.AsNoTracking()
                .Where(a => a.ShowId != null
                    && (others.Contains(a.ShowId.Value)
                        || (a.OwnerId == user.UserId && own.Contains(a.ShowId.Value))))
                .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id)
                .Take(MaxListed)
                // Un montage pas encore accepté se suit depuis la tâche, pas depuis le son.
                .Include(a => a.Versions.Where(v => v.MontageTaskId == null || v.WasRetained).OrderBy(v => v.Number))
                .ToListAsync(cancellationToken);
            var expected = await db.Shows.IgnoreQueryFilters()
                .Where(s => s.ExpectedSeconds != null)
                .ToDictionaryAsync(s => s.Id, s => s.ExpectedSeconds, cancellationToken);

            // Requête à part : ignorer les filtres vaut pour toute la requête, sons supprimés compris.
            var ownerIds = assets.Select(a => a.OwnerId).Distinct().ToList();
            var owners = await db.Users.IgnoreQueryFilters()
                .Where(u => ownerIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.Name, cancellationToken);
            var clock = await SegmentEndpoints.ClockAsync(db, time, cancellationToken);
            return assets.Select(a => new SoundView(
                a.Id,
                a.ShowId,
                a.Title,
                a.OwnerId is { } owner ? owners[owner] : string.Empty,
                a.Status,
                a.Rejection,
                a.DurationMs,
                a.CreatedAt,
                a.CurrentVersionId,
                [.. a.Versions.Select(View)],
                a.Status == AudioStatus.Ready && a.Versions.Find(v => v.Id == a.CurrentVersionId) is { } current
                    ? AudioCorrection.Warnings(current, expected.GetValueOrDefault(a.ShowId!.Value))
                    : [],
                CanEdit(user, a),
                a.ExpiresAt is { } end ? SegmentEndpoints.Local(clock, end) : null,
                a.ExpiresAt <= clock.UtcNow,
                a.EditStatus));
        }).RequireActiveAccount();

        // Jamais d'adresse publique : chaque écoute passe par le contrôle des droits.
        sounds.MapGet("/{id:guid}/preview", async (
            Guid id,
            Guid? version,
            HttpContext context,
            PortalDbContext db,
            AudioStorage storage,
            CancellationToken cancellationToken) =>
        {
            if (await VisibleAsync(id, context, db, cancellationToken) is not { Status: AudioStatus.Ready } asset)
            {
                return NotFound();
            }

            // Sans version demandée : celle qui est retenue. Celle d'un autre son n'existe pas ici.
            var wanted = version ?? asset.CurrentVersionId;
            var fileId = await db.AudioVersions.Where(v => v.AssetId == asset.Id && v.Id == wanted
                    && (v.MontageTaskId == null || v.WasRetained))
                .Select(v => (Guid?)v.FileId).SingleOrDefaultAsync(cancellationToken);
            var path = fileId is { } file ? storage.PreviewPath(file) : null;
            if (!File.Exists(path))
            {
                return NotFound();
            }

            context.Response.Headers.CacheControl = "private, no-cache";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(path, "audio/mpeg", enableRangeProcessing: true);
        }).RequireActiveAccount();

        // Avant ou après correction : l'original reste toujours disponible.
        sounds.MapPut("/{id:guid}/version", async (
            Guid id,
            VersionRequest request,
            HttpContext context,
            PortalDbContext db,
            AuditLog audit,
            SegmentService segments,
            CancellationToken cancellationToken) =>
        {
            if (await VisibleAsync(id, context, db, cancellationToken) is not { Status: AudioStatus.Ready } asset)
            {
                return NotFound();
            }

            if (!CanEdit(context.Features.GetRequiredFeature<SignedInUser>(), asset))
            {
                return ApiErrors.Problem(StatusCodes.Status403Forbidden, ApiErrors.Forbidden);
            }

            var versions = await db.AudioVersions
                .Where(v => v.AssetId == asset.Id && (v.MontageTaskId == null || v.WasRetained))
                .ToListAsync(cancellationToken);
            if (versions.Find(v => v.Id == request.VersionId) is not { } chosen)
            {
                return NotFound();
            }

            if (chosen.Id != asset.CurrentVersionId)
            {
                var before = versions.Find(v => v.Id == asset.CurrentVersionId);
                await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
                asset.Retain(chosen);
                audit.Add(
                    asset.StationId, AuditActions.AudioVersionChosen, "audio", asset.Id, asset.Title,
                    before is null ? null : new { before.Number, before.Origin }, new { chosen.Number, chosen.Origin });
                await db.SaveChangesAsync(cancellationToken);
                try
                {
                    await segments.SoundChangedAsync(Actor(context), asset, cancellationToken);
                }
                catch (PlayoutException exception)
                {
                    return SegmentEndpoints.ToProblem(exception.Code);
                }

                await transaction.CommitAsync(cancellationToken);
            }

            return Results.NoContent();
        }).RequireActiveAccount();

        // Forme d'onde fine de l'original, pour placer les coupes (CHR-08). 202 : le worker la prépare.
        sounds.MapGet("/{id:guid}/peaks", async (
            Guid id,
            HttpContext context,
            PortalDbContext db,
            AudioEdits edits,
            CancellationToken cancellationToken) =>
        {
            if (await VisibleAsync(id, context, db, cancellationToken) is not { Status: AudioStatus.Ready } asset)
            {
                return NotFound();
            }

            return CanEdit(context.Features.GetRequiredFeature<SignedInUser>(), asset)
                ? await PeaksAsync(asset, context, edits, cancellationToken)
                : ApiErrors.Problem(StatusCodes.Status403Forbidden, ApiErrors.Forbidden);
        }).RequireActiveAccount();

        // La découpe devient une version de plus, à choisir ensuite : rien ne change à l'antenne (ADR-52).
        sounds.MapPost("/{id:guid}/edit", async (
            Guid id,
            AudioEdit request,
            HttpContext context,
            PortalDbContext db,
            AudioEdits edits,
            CancellationToken cancellationToken) =>
        {
            if (await VisibleAsync(id, context, db, cancellationToken) is not { } asset)
            {
                return NotFound();
            }

            return CanEdit(context.Features.GetRequiredFeature<SignedInUser>(), asset)
                ? await EditAsync(asset, request, edits, cancellationToken)
                : ApiErrors.Problem(StatusCodes.Status403Forbidden, ApiErrors.Forbidden);
        }).RequireActiveAccount();

        sounds.MapPut("/{id:guid}/expiry", async (
            Guid id,
            ExpiryRequest request,
            HttpContext context,
            PortalDbContext db,
            AuditLog audit,
            SegmentService segments,
            VoiceTrackService voices,
            TimeProvider time,
            CancellationToken cancellationToken) =>
        {
            if (await VisibleAsync(id, context, db, cancellationToken) is not { } asset)
            {
                return NotFound();
            }

            if (!CanEdit(context.Features.GetRequiredFeature<SignedInUser>(), asset))
            {
                return ApiErrors.Problem(StatusCodes.Status403Forbidden, ApiErrors.Forbidden);
            }

            if (request.Date is null != request.Time is null)
            {
                return ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest);
            }

            DateTimeOffset? expiresAt = null;
            if (request is { Date: { } date, Time: { } hour })
            {
                var clock = await SegmentEndpoints.ClockAsync(db, time, cancellationToken);
                expiresAt = clock.Resolve(date, new TimeOnly(hour.Hour, hour.Minute)).Utc;
            }

            if (expiresAt == asset.ExpiresAt)
            {
                return Results.NoContent();
            }

            var before = asset.ExpiresAt;
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            asset.ExpiresAt = expiresAt;
            audit.Add(
                asset.StationId, AuditActions.AudioExpiryChanged, "audio", asset.Id, asset.Title,
                new { ExpiresAt = before }, new { ExpiresAt = expiresAt });
            await db.SaveChangesAsync(cancellationToken);
            try
            {
                await segments.ExpiryChangedAsync(Actor(context), asset, cancellationToken);
                await voices.SoundChangedAsync(asset, false, cancellationToken);
            }
            catch (PlayoutException exception)
            {
                return SegmentEndpoints.ToProblem(exception.Code);
            }

            await transaction.CommitAsync(cancellationToken);
            return Results.NoContent();
        }).RequireActiveAccount();

        sounds.MapDelete("/{id:guid}", async (
            Guid id,
            HttpContext context,
            PortalDbContext db,
            AudioUploads service,
            SegmentService segments,
            VoiceTrackService voices,
            MontageService montage,
            CancellationToken cancellationToken) =>
        {
            if (await VisibleAsync(id, context, db, cancellationToken) is not { } asset)
            {
                return NotFound();
            }

            if (!CanEdit(context.Features.GetRequiredFeature<SignedInUser>(), asset))
            {
                return ApiErrors.Problem(StatusCodes.Status403Forbidden, ApiErrors.Forbidden);
            }

            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            // La tâche de montage d'abord, comme à l'acceptation : sinon les deux verrous se croisent.
            await montage.SoundRemovedAsync(Actor(context), asset, cancellationToken);
            try
            {
                await segments.SoundRemovedAsync(Actor(context), asset.Id, cancellationToken);
                await voices.SoundChangedAsync(asset, true, cancellationToken);
            }
            catch (PlayoutException exception)
            {
                return SegmentEndpoints.ToProblem(exception.Code);
            }

            await service.DeleteAsync(asset, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Results.NoContent();
        }).RequireActiveAccount();
    }

    private static SegmentActor Actor(HttpContext context) => SegmentEndpoints.Actor(context);

    private static bool CanDeposit(SignedInUser user, Guid showId) =>
        user.Rights.Allows(PortalAction.SubmitSegments, AccessLevel.Write, showId);

    private static bool CanSeeOthers(SignedInUser user, Guid showId) =>
        user.Rights.Allows(PortalAction.ViewOthersSegments, AccessLevel.Write, showId);

    /// <summary>Le découper, choisir sa version ou le supprimer.</summary>
    private static bool CanEdit(SignedInUser user, AudioAsset asset) =>
        asset.ShowId is { } showId
        && ((asset.OwnerId == user.UserId && CanDeposit(user, showId))
            || user.Rights.Allows(PortalAction.ApproveSegments, AccessLevel.Write, showId));

    private static async Task<AudioAsset?> VisibleAsync(
        Guid id, HttpContext context, PortalDbContext db, CancellationToken cancellationToken)
    {
        var user = context.Features.GetRequiredFeature<SignedInUser>();
        var asset = await db.AudioAssets.SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        return asset?.ShowId is { } showId
            && (CanSeeOthers(user, showId) || (asset.OwnerId == user.UserId && CanDeposit(user, showId)))
                ? asset
                : null;
    }

    /// <summary>La tâche que cette personne monte en ce moment, sinon rien.</summary>
    private static async Task<MontageTask?> MontageWorkAsync(
        Guid taskId, SignedInUser user, PortalDbContext db, CancellationToken cancellationToken) =>
        await db.MontageTasks.AsNoTracking().SingleOrDefaultAsync(t => t.Id == taskId, cancellationToken)
            is { } task
        && MontageStatus.IsWorkable(task.Status)
        && MontageAccess.IsEditorOf(user.UserId, user.Rights, task)
            ? task
            : null;

    /// <summary>L'envoi d'un autre, ou d'une émission perdue depuis : comme s'il n'existait pas.</summary>
    private static async Task<AudioUpload?> OwnUploadAsync(
        Guid id, HttpContext context, PortalDbContext db, CancellationToken cancellationToken)
    {
        var user = context.Features.GetRequiredFeature<SignedInUser>();
        var upload = await db.AudioUploads.SingleOrDefaultAsync(
            u => u.Id == id && u.OwnerId == user.UserId, cancellationToken);
        if (upload is null)
        {
            return null;
        }

        if (upload.ShowId is { } showId)
        {
            return CanDeposit(user, showId)
                && await db.Shows.AnyAsync(s => s.Id == showId && s.IsActive, cancellationToken)
                    ? upload
                    : null;
        }

        // Les droits sur la partie sont relus à l'ouverture et à la fin, sous verrou.
        if (upload.RecordingPartId is { } partId)
        {
            var showOfPart = await db.Recordings.Where(r => r.Parts.Any(p => p.Id == partId))
                .Select(r => (Guid?)r.ShowId).SingleOrDefaultAsync(cancellationToken);
            return showOfPart is { } owner && RecordingService.CanWrite(user.Rights, owner) ? upload : null;
        }

        if (upload.MontageTaskId is { } taskId)
        {
            return await MontageWorkAsync(taskId, user, db, cancellationToken) is null ? null : upload;
        }

        if (upload.IsJingle)
        {
            return user.Rights.Allows(PortalAction.AdBreaks, AccessLevel.Write) ? upload : null;
        }

        return user.Rights.Allows(PortalAction.Campaigns, AccessLevel.Write)
            && await db.Campaigns.AnyAsync(
                c => c.Id == upload.CampaignId && c.Status != CampaignStatus.Cancelled
                    && c.Status != CampaignStatus.Closed, cancellationToken)
                ? upload
                : null;
    }

    internal static VersionView View(AudioVersion version) =>
        new(version.Id, version.MontageTaskId is null ? version.Origin : AudioOrigin.Montage, version.DurationMs, version.Lufs, version.PeakDb,
            version.LeadingSilenceMs, version.TrailingSilenceMs, version.Peaks,
            version.Edits is { } edits ? JsonSerializer.Deserialize<AudioEdit>(edits, JsonSerializerOptions.Web) : null);

    /// <summary>Commun aux sons, aux spots et aux jingles. Les droits sont contrôlés avant.</summary>
    internal static async Task<IResult> EditAsync(
        AudioAsset asset, AudioEdit edit, AudioEdits edits, CancellationToken cancellationToken) =>
        await edits.RequestAsync(asset, edit, cancellationToken) switch
        {
            null => Results.Accepted(),
            EditError.NotReady => ApiErrors.Problem(StatusCodes.Status409Conflict, ApiErrors.AudioNotReady),
            EditError.Running => ApiErrors.Problem(StatusCodes.Status409Conflict, ApiErrors.AudioEditRunning),
            EditError.StorageFull =>
                ApiErrors.Problem(StatusCodes.Status507InsufficientStorage, ApiErrors.StorageFull),
            _ => ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.AudioEditInvalid),
        };

    /// <inheritdoc cref="EditAsync"/>
    internal static async Task<IResult> PeaksAsync(
        AudioAsset asset, HttpContext context, AudioEdits edits, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "private, no-cache";
        context.Response.Headers.XContentTypeOptions = "nosniff";
        return await edits.PeaksAsync(asset, cancellationToken) is { } path
            ? Results.File(path, "application/octet-stream")
            : Results.Accepted();
    }

    private static UploadView View(AudioUpload upload) =>
        new(upload.Id, upload.SizeBytes, upload.ReceivedBytes, AudioRules.ChunkBytes);

    internal static IResult ToProblem(UploadError error) => error switch
    {
        UploadError.TooLarge => ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.AudioTooLarge),
        UploadError.StorageFull => ApiErrors.Problem(StatusCodes.Status507InsufficientStorage, ApiErrors.StorageFull),
        UploadError.OffsetMismatch => ApiErrors.Problem(StatusCodes.Status409Conflict, ApiErrors.UploadOffset),
        UploadError.ChunkCorrupted => ApiErrors.Problem(StatusCodes.Status409Conflict, ApiErrors.UploadCorrupted),
        UploadError.Incomplete => ApiErrors.Problem(StatusCodes.Status409Conflict, ApiErrors.UploadIncomplete),
        UploadError.Closed => NotFound(),
        _ => ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest),
    };

    private static IResult NotFound() => ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound);
}
