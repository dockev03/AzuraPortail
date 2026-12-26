using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Montage;
using AzuraPortail.Core.Playout;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Montage;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Api;

public static class MontageEndpoints
{
    private const int MaxListed = 200;

    public sealed record OrderRequest(string Instructions, DateOnly Date, TimeOnly Time, Guid? EditorId = null);

    public sealed record CreateRequest(
        Guid SoundId, string Instructions, DateOnly Date, TimeOnly Time, Guid? EditorId = null);

    public sealed record VersionRequest(Guid VersionId);

    public sealed record ReturnRequest(Guid VersionId, string Reason);

    public sealed record CommentRequest(Guid VersionId, string Text, int? PositionMs = null);

    public sealed record EditorView(Guid Id, string Name);

    public sealed record CommentView(
        Guid Id, Guid VersionId, int? PositionMs, string Text, string Author,
        SegmentEndpoints.LocalTimeView Created, bool Mine);

    /// <summary>
    /// Une tâche vue par la personne connectée. <paramref name="Seat"/> « offered » ou « past » : ni commentaires ni
    /// rendus, et « past » n'a ni consignes ni son.
    /// </summary>
    public sealed record TaskView(
        Guid Id,
        Guid SoundId,
        Guid ShowId,
        string Show,
        string Title,
        string Status,
        string Seat,
        SegmentEndpoints.LocalTimeView Due,
        bool IsOverdue,
        string Requester,
        Guid? EditorId,
        string? Editor,
        string? Instructions,
        string? ReturnReason,
        string? RenderStatus,
        string? RenderError,
        AudioEndpoints.VersionView? Source,
        AudioEndpoints.VersionView? Draft,
        IReadOnlyList<AudioEndpoints.VersionView> Delivered,
        IReadOnlyList<CommentView> Comments,
        bool CanWork,
        bool CanTake,
        bool CanRelease,
        bool CanManage);

    public static void MapMontage(this IEndpointRouteBuilder routes)
    {
        var montage = routes.MapGroup("/api/montage");

        montage.MapGet("", async (
            HttpContext context, PortalDbContext db, TimeProvider time, CancellationToken cancellationToken) =>
            Results.Ok(await ListAsync(context, db, time, cancellationToken))).RequireActiveAccount();

        montage.MapGet("/editors", async (
            Guid showId, HttpContext context, MontageService service, CancellationToken cancellationToken) =>
        {
            var rights = context.Features.GetRequiredFeature<SignedInUser>().Rights;
            if (!rights.Allows(PortalAction.SubmitSegments, AccessLevel.Write, showId)
                && !rights.Allows(PortalAction.ApproveSegments, AccessLevel.Write, showId))
            {
                return ApiErrors.Problem(StatusCodes.Status403Forbidden, ApiErrors.Forbidden);
            }

            var editors = await service.EditorsAsync(showId, cancellationToken);
            return Results.Ok(editors.Select(u => new EditorView(u.Id, u.Name)));
        }).RequireActiveAccount();

        montage.MapPost("", async (
            CreateRequest request, HttpContext context, MontageService service,
            CancellationToken cancellationToken) =>
        {
            var (error, id) = await service.RequestAsync(
                SegmentEndpoints.Actor(context), request.SoundId,
                new(request.EditorId, request.Instructions, request.Date, request.Time), cancellationToken);
            return error is null
                ? Results.Json(new { id }, statusCode: StatusCodes.Status201Created)
                : ToProblem(error);
        }).RequireActiveAccount();

        montage.MapPut("/{id:guid}", async (
            Guid id, OrderRequest request, HttpContext context, MontageService service,
            CancellationToken cancellationToken) =>
            Done(await service.UpdateAsync(
                SegmentEndpoints.Actor(context), id,
                new(request.EditorId, request.Instructions, request.Date, request.Time), cancellationToken)))
            .RequireActiveAccount();

        montage.MapPost("/{id:guid}/take", async (
            Guid id, HttpContext context, MontageService service, CancellationToken cancellationToken) =>
            Done(await service.TakeAsync(SegmentEndpoints.Actor(context), id, cancellationToken)))
            .RequireActiveAccount();

        montage.MapPost("/{id:guid}/release", async (
            Guid id, HttpContext context, MontageService service, CancellationToken cancellationToken) =>
            Done(await service.ReleaseAsync(SegmentEndpoints.Actor(context), id, cancellationToken)))
            .RequireActiveAccount();

        montage.MapPost("/{id:guid}/deliver", async (
            Guid id, VersionRequest request, HttpContext context, MontageService service,
            CancellationToken cancellationToken) =>
            Done(await service.DeliverAsync(
                SegmentEndpoints.Actor(context), id, request.VersionId, cancellationToken)))
            .RequireActiveAccount();

        montage.MapPost("/{id:guid}/return", async (
            Guid id, ReturnRequest request, HttpContext context, MontageService service,
            CancellationToken cancellationToken) =>
            Done(await service.ReturnAsync(
                SegmentEndpoints.Actor(context), id, request.VersionId, request.Reason, cancellationToken)))
            .RequireActiveAccount();

        montage.MapPost("/{id:guid}/accept", async (
            Guid id, VersionRequest request, HttpContext context, MontageService service,
            CancellationToken cancellationToken) =>
        {
            try
            {
                return Done(await service.AcceptAsync(
                    SegmentEndpoints.Actor(context), id, request.VersionId, cancellationToken));
            }
            catch (PlayoutException exception)
            {
                return SegmentEndpoints.ToProblem(exception.Code);
            }
        }).RequireActiveAccount();

        montage.MapPost("/{id:guid}/cancel", async (
            Guid id, HttpContext context, MontageService service, CancellationToken cancellationToken) =>
            Done(await service.CancelAsync(SegmentEndpoints.Actor(context), id, cancellationToken)))
            .RequireActiveAccount();

        montage.MapPost("/{id:guid}/comments", async (
            Guid id, CommentRequest request, HttpContext context, MontageService service,
            CancellationToken cancellationToken) =>
        {
            var (error, comment) = await service.CommentAsync(
                SegmentEndpoints.Actor(context), id, request.VersionId, request.PositionMs, request.Text,
                cancellationToken);
            return error is null
                ? Results.Json(new { id = comment }, statusCode: StatusCodes.Status201Created)
                : ToProblem(error);
        }).RequireActiveAccount();

        montage.MapDelete("/{id:guid}/comments/{commentId:guid}", async (
            Guid id, Guid commentId, HttpContext context, MontageService service,
            CancellationToken cancellationToken) =>
            Done(await service.DeleteCommentAsync(
                SegmentEndpoints.Actor(context), id, commentId, cancellationToken)))
            .RequireActiveAccount();

        montage.MapGet("/{id:guid}/preview", async (
            Guid id, Guid version, HttpContext context, PortalDbContext db, AudioStorage storage,
            CancellationToken cancellationToken) =>
        {
            if (await SeatAsync(id, context, db, cancellationToken) is not { } found)
            {
                return NotFound();
            }

            var (task, _, seat, isEditor) = found;
            var audible = seat is not (MontageSeat.None or MontageSeat.PastEditor)
                ? await db.AudioVersions.AsNoTracking().SingleOrDefaultAsync(
                    v => v.Id == version && v.AssetId == task.AssetId, cancellationToken)
                : null;
            var allowed = audible is not null
                && (audible.Id == task.SourceVersionId
                    || (seat != MontageSeat.Offered && audible.MontageTaskId == task.Id && audible.DeliveredAt != null)
                    || (isEditor && audible.Id == task.DraftVersionId));
            var path = allowed ? storage.PreviewPath(audible!.FileId) : null;
            if (!File.Exists(path))
            {
                return NotFound();
            }

            context.Response.Headers.CacheControl = "private, no-cache";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(path, "audio/mpeg", enableRangeProcessing: true);
        }).RequireActiveAccount();

        // Forme d'onde fine du brut, pour la découpe. 202 : le worker la prépare.
        montage.MapGet("/{id:guid}/peaks", async (
            Guid id, HttpContext context, PortalDbContext db, AudioEdits edits,
            CancellationToken cancellationToken) =>
            await SeatAsync(id, context, db, cancellationToken) is { IsEditor: true } found
                && MontageStatus.IsWorkable(found.Task.Status)
                    ? await AudioEndpoints.PeaksAsync(found.Asset, context, edits, cancellationToken)
                    : NotFound()).RequireActiveAccount();

        // Le brut tel qu'il est, pour monter avec un autre outil. Chaque téléchargement est au journal.
        montage.MapGet("/{id:guid}/source", async (
            Guid id, HttpContext context, PortalDbContext db, AudioStorage storage, AuditLog audit,
            CancellationToken cancellationToken) =>
        {
            if (await SeatAsync(id, context, db, cancellationToken) is not { } found
                || found.Seat is not (MontageSeat.Manager or MontageSeat.Editor))
            {
                return NotFound();
            }

            var source = await db.AudioVersions.AsNoTracking()
                .SingleAsync(v => v.Id == found.Task.SourceVersionId, cancellationToken);
            var path = storage.SourcePath(source);
            if (!File.Exists(path))
            {
                return NotFound();
            }

            audit.Add(
                found.Task.StationId, AuditActions.MontageSourceDownloaded, "montage", found.Task.Id,
                found.Asset.Title);
            await db.SaveChangesAsync(cancellationToken);
            context.Response.Headers.CacheControl = "private, no-store";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            var extension = source.Format is "mp3" or "wav" or "flac" or "aac" or "ogg" ? source.Format : "bin";
            var name = new string([.. found.Asset.Title.Where(c => !char.IsControl(c) && c is not ('/' or '\\'))]);
            return Results.File(path, "application/octet-stream", $"{name}.{extension}");
        }).RequireActiveAccount();

        montage.MapPost("/{id:guid}/edit", async (
            Guid id, AudioEdit request, HttpContext context, MontageService service,
            CancellationToken cancellationToken) =>
            await service.CutAsync(SegmentEndpoints.Actor(context), id, request, cancellationToken) is { } error
                ? ToProblem(error)
                : Results.Accepted()).RequireActiveAccount();
    }

    internal static IResult ToProblem(string code) => ApiErrors.Problem(
        code switch
        {
            MontageErrors.NotFound => StatusCodes.Status404NotFound,
            MontageErrors.Forbidden => StatusCodes.Status403Forbidden,
            MontageErrors.Invalid or MontageErrors.Due or MontageErrors.Editor or ApiErrors.AudioEditInvalid =>
                StatusCodes.Status400BadRequest,
            MontageErrors.StorageFull => StatusCodes.Status507InsufficientStorage,
            _ => StatusCodes.Status409Conflict,
        },
        code);

    private static IResult Done(string? error) => error is null ? Results.NoContent() : ToProblem(error);

    private static IResult NotFound() => ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound);

    private static async Task<(MontageTask Task, AudioAsset Asset, MontageSeat Seat, bool IsEditor)?> SeatAsync(
        Guid id, HttpContext context, PortalDbContext db, CancellationToken cancellationToken)
    {
        var user = context.Features.GetRequiredFeature<SignedInUser>();
        var task = await db.MontageTasks.AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, cancellationToken);
        var asset = task is null
            ? null
            : await db.AudioAssets.SingleOrDefaultAsync(a => a.Id == task.AssetId, cancellationToken);
        if (task is null || asset is null)
        {
            return null;
        }

        var seat = MontageAccess.SeatOf(user.UserId, user.Rights, task, asset);
        var isEditor = MontageStatus.IsActive(task.Status)
            && MontageAccess.IsEditorOf(user.UserId, user.Rights, task);
        return seat == MontageSeat.None ? null : (task, asset, seat, isEditor);
    }

    private static async Task<IReadOnlyList<TaskView>> ListAsync(
        HttpContext context, PortalDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        var user = context.Features.GetRequiredFeature<SignedInUser>();

        // En cours d'abord, les plus pressées en tête, puis les dernières acceptées.
        var tasks = await db.MontageTasks.AsNoTracking()
            .Where(t => t.Status != MontageStatus.Cancelled)
            .OrderBy(t => t.Status == MontageStatus.Accepted)
            .ThenBy(t => t.Status == MontageStatus.Accepted ? null : (DateTimeOffset?)t.DueAt)
            .ThenByDescending(t => t.CreatedAt)
            .ToListAsync(cancellationToken);
        var assetIds = tasks.Select(t => t.AssetId).ToList();
        var assets = await db.AudioAssets.AsNoTracking().Where(a => assetIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, cancellationToken);
        var visible = tasks
            .Where(t => assets.ContainsKey(t.AssetId))
            .Select(t => (Task: t, Seat: MontageAccess.SeatOf(user.UserId, user.Rights, t, assets[t.AssetId])))
            .Where(t => t.Seat != MontageSeat.None)
            .Take(MaxListed)
            .ToList();

        var ids = visible.Select(t => t.Task.Id).ToList();
        var comments = await db.MontageComments.AsNoTracking().Where(c => ids.Contains(c.TaskId))
            .OrderBy(c => c.CreatedAt).ThenBy(c => c.Id).ToListAsync(cancellationToken);
        var sources = visible.Select(t => t.Task.SourceVersionId).ToList();
        var versions = await db.AudioVersions.AsNoTracking()
            .Where(v => sources.Contains(v.Id) || (v.MontageTaskId != null && ids.Contains(v.MontageTaskId.Value)))
            .OrderBy(v => v.Number).ToListAsync(cancellationToken);
        var userIds = visible.SelectMany(t => new[] { t.Task.RequestedById, t.Task.EditorId ?? t.Task.RequestedById })
            .Concat(comments.Select(c => c.AuthorId)).Distinct().ToList();
        var names = await db.Users.IgnoreQueryFilters().Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.Name, cancellationToken);
        var shows = await db.Shows.IgnoreQueryFilters().ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
        var clock = await SegmentEndpoints.ClockAsync(db, time, cancellationToken);

        return [.. visible.Select(item =>
        {
            var (task, seat) = item;
            var full = seat is MontageSeat.Manager or MontageSeat.Editor;
            var audible = seat != MontageSeat.PastEditor;
            var isEditor = MontageStatus.IsActive(task.Status)
                && MontageAccess.IsEditorOf(user.UserId, user.Rights, task);
            AudioEndpoints.VersionView? Version(Guid? id) =>
                versions.Find(v => v.Id == id) is { } version ? AudioEndpoints.View(version) : null;
            return new TaskView(
                task.Id,
                task.AssetId,
                task.ShowId,
                shows[task.ShowId],
                assets[task.AssetId].Title,
                task.Status,
                seat switch
                {
                    MontageSeat.Manager => "manager",
                    MontageSeat.Editor => "editor",
                    MontageSeat.Offered => "offered",
                    _ => "past",
                },
                SegmentEndpoints.Local(clock, task.DueAt),
                MontageRules.IsOverdue(task.Status, task.DueAt, clock.UtcNow),
                names[task.RequestedById],
                task.EditorId,
                task.EditorId is { } editor ? names[editor] : null,
                audible ? task.Instructions : null,
                full ? task.ReturnReason : null,
                isEditor ? task.RenderStatus : null,
                isEditor ? task.RenderError : null,
                audible ? Version(task.SourceVersionId) : null,
                isEditor ? Version(task.DraftVersionId) : null,
                full
                    ? [.. versions.Where(v => v.MontageTaskId == task.Id && v.DeliveredAt != null)
                        .Select(AudioEndpoints.View)]
                    : [],
                full
                    ? [.. comments.Where(c => c.TaskId == task.Id).Select(c => new CommentView(
                        c.Id, c.VersionId, c.PositionMs, c.Text, names[c.AuthorId],
                        SegmentEndpoints.Local(clock, c.CreatedAt),
                        c.AuthorId == user.UserId && MontageStatus.IsActive(task.Status)))]
                    : [],
                isEditor && MontageStatus.IsWorkable(task.Status),
                task.Status == MontageStatus.Open && user.Rights.HasRole(Role.Editor, task.ShowId),
                isEditor && task.OpenToAll && MontageStatus.IsWorkable(task.Status),
                seat == MontageSeat.Manager);
        })];
    }
}
