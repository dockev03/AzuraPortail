using AzuraPortail.Core.Access;
using AzuraPortail.Core.Accounts;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Montage;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Notifications;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Segments;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Montage;

public static class MontageErrors
{
    public const string NotFound = "not_found";
    public const string Forbidden = "forbidden";
    public const string Invalid = "invalid_request";
    public const string SoundNotReady = "audio_not_ready";
    public const string StorageFull = "storage_full";

    /// <summary>Ce son a déjà une tâche en cours.</summary>
    public const string Active = "montage_active";

    /// <summary>Un autre monteur l'a prise avant.</summary>
    public const string Taken = "montage_taken";

    /// <summary>La tâche a changé depuis l'affichage.</summary>
    public const string Changed = "montage_changed";

    public const string Editor = "montage_editor";
    public const string Due = "montage_due";
    public const string Rendering = "montage_rendering";
    public const string Comments = "montage_comments_full";
}

/// <summary>Ce qu'on demande au monteur. <paramref name="EditorId"/> nul : ouverte à tous.</summary>
public sealed record MontageOrder(Guid? EditorId, string Instructions, DateOnly Date, TimeOnly Time);

/// <summary>
/// Circuit de montage (CHR-09). Les droits sont contrôlés ici, tâche par tâche. Chaque changement verrouille la tâche :
/// deux décisions simultanées se suivent, la seconde voit la première.
/// </summary>
public sealed class MontageService(
    PortalDbContext db,
    AudioStorage storage,
    AuditLog audit,
    JobQueue queue,
    NotificationService notifications,
    SegmentService segments,
    TimeProvider timeProvider)
{
    private const string Entity = "montage";

    /// <summary>Fichiers de brouillons écartés, effacés une fois la décision enregistrée.</summary>
    private readonly List<Guid> _erased = [];

    public async Task<(string? Error, Guid Id)> RequestAsync(
        SegmentActor actor, Guid soundId, MontageOrder order, CancellationToken cancellationToken)
    {
        var asset = await db.AudioAssets.SingleOrDefaultAsync(a => a.Id == soundId, cancellationToken);
        if (asset is not { ShowId: { } showId, Kind: AudioKind.Segment }
            || !MontageAccess.CanManage(actor.UserId, actor.Rights, asset))
        {
            return (MontageErrors.NotFound, default);
        }

        var source = await db.AudioVersions.SingleOrDefaultAsync(
            v => v.AssetId == asset.Id && v.Number == 1, cancellationToken);
        if (asset.Status != AudioStatus.Ready || source is null)
        {
            return (MontageErrors.SoundNotReady, default);
        }

        var (error, instructions, dueAt) = await CheckAsync(showId, order, null, cancellationToken);
        if (error is not null)
        {
            return (error, default);
        }

        var task = new MontageTask
        {
            StationId = asset.StationId,
            ShowId = showId,
            AssetId = asset.Id,
            SourceVersionId = source.Id,
            RequestedById = actor.UserId,
            EditorId = order.EditorId,
            OpenToAll = order.EditorId is null,
            Instructions = instructions,
            DueAt = dueAt,
            Status = order.EditorId is null ? MontageStatus.Open : MontageStatus.Assigned,
        };

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Deux demandes sur le même son se suivent : la seconde voit la première.
        await db.AudioAssets.Where(a => a.Id == asset.Id).ExecuteUpdateAsync(
            set => set.SetProperty(a => a.UpdatedAt, timeProvider.GetUtcNow()), cancellationToken);
        if (await db.MontageTasks.AnyAsync(
            t => t.AssetId == asset.Id && MontageStatus.Active.Contains(t.Status), cancellationToken))
        {
            return (MontageErrors.Active, default);
        }

        db.MontageTasks.Add(task);
        Log(AuditActions.MontageRequested, task, asset, new { task.EditorId, task.DueAt });
        await db.SaveChangesAsync(cancellationToken);
        await AnnounceAsync(actor, task, asset, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (null, task.Id);
    }

    /// <summary>Consignes, échéance et monteur. Changer de monteur ferme l'accès à l'ancien.</summary>
    public Task<string?> UpdateAsync(
        SegmentActor actor, Guid id, MontageOrder order, CancellationToken cancellationToken) =>
        ChangeAsync(actor, id, async (task, asset, seat) =>
        {
            if (seat != MontageSeat.Manager)
            {
                return MontageErrors.Forbidden;
            }

            if (!MontageStatus.IsActive(task.Status))
            {
                return MontageErrors.Changed;
            }

            var (error, instructions, dueAt) = await CheckAsync(task.ShowId, order, task.DueAt, cancellationToken);
            if (error is not null)
            {
                return error;
            }

            var previous = task.EditorId;
            var reassigned = order.EditorId != previous;
            if (reassigned && task.Status == MontageStatus.Delivered)
            {
                return MontageErrors.Changed; // Un rendu attend : l'accepter ou le renvoyer d'abord.
            }

            task.Instructions = instructions;
            if (dueAt != task.DueAt)
            {
                task.DueAt = dueAt;
                task.OverdueAlertedAt = null;
            }

            Log(AuditActions.MontageUpdated, task, asset, new { order.EditorId, DueAt = dueAt });
            if (!reassigned)
            {
                return null;
            }

            await DropDraftAsync(task, cancellationToken);
            task.EditorId = order.EditorId;
            task.OpenToAll = order.EditorId is null;
            task.ReturnReason = null;
            task.Status = order.EditorId is null ? MontageStatus.Open : MontageStatus.Assigned;
            await NotifyAsync(actor, previous, NotificationType.MontageWithdrawn, task, asset, cancellationToken);
            await AnnounceAsync(actor, task, asset, cancellationToken);
            return null;
        }, cancellationToken);

    public Task<string?> TakeAsync(SegmentActor actor, Guid id, CancellationToken cancellationToken) =>
        ChangeAsync(actor, id, (task, asset, _) =>
        {
            if (!MontageAccess.CanMount(actor.Rights, task.ShowId))
            {
                return Done(MontageErrors.Forbidden);
            }

            if (task.Status != MontageStatus.Open)
            {
                return Done(MontageErrors.Taken);
            }

            task.EditorId = actor.UserId;
            task.Status = MontageStatus.Assigned;
            Log(AuditActions.MontageTaken, task, asset);
            return Done(null);
        }, cancellationToken, takeable: true);

    /// <summary>Seule une tâche prise parmi les ouvertes se relâche.</summary>
    public Task<string?> ReleaseAsync(SegmentActor actor, Guid id, CancellationToken cancellationToken) =>
        ChangeAsync(actor, id, async (task, asset, _) =>
        {
            if (!MontageAccess.IsEditorOf(actor.UserId, actor.Rights, task) || !task.OpenToAll)
            {
                return MontageErrors.Forbidden;
            }

            if (!MontageStatus.IsWorkable(task.Status))
            {
                return MontageErrors.Changed;
            }

            await DropDraftAsync(task, cancellationToken);
            task.EditorId = null;
            task.ReturnReason = null;
            task.Status = MontageStatus.Open;
            Log(AuditActions.MontageReleased, task, asset);
            return null;
        }, cancellationToken);

    /// <summary>Découpe du brut par le portail : un brouillon de plus, à écouter puis à rendre.</summary>
    public Task<string?> CutAsync(
        SegmentActor actor, Guid id, AudioEdit edit, CancellationToken cancellationToken) =>
        ChangeAsync(actor, id, async (task, asset, _) =>
        {
            if (CannotWork(actor, task) is { } refused)
            {
                return refused;
            }

            var source = await db.AudioVersions.AsNoTracking()
                .SingleAsync(v => v.Id == task.SourceVersionId, cancellationToken);
            if (source.DurationMs is not { } duration || !edit.IsValidFor(duration))
            {
                return "audio_edit_invalid";
            }

            if (storage.Space().Free - (edit.DurationMs / 1000 * CorrectAudio.MaxBytesPerSecond)
                < AudioRules.ReservedDiskBytes)
            {
                return MontageErrors.StorageFull;
            }

            await StartRenderAsync(
                task, new MontageRenderPayload(task.Id, Guid.CreateVersion7(), source.OriginalName, edit),
                cancellationToken);
            return null;
        }, cancellationToken);

    /// <summary>Le fichier envoyé par le monteur devient un brouillon, après vérification.</summary>
    public async Task<(string? Error, Guid AssetId)> UploadedAsync(
        SegmentActor actor, AudioUpload upload, CancellationToken cancellationToken)
    {
        Guid assetId = default;
        var error = await ChangeAsync(actor, upload.MontageTaskId!.Value, async (task, asset, _) =>
        {
            if (CannotWork(actor, task) is { } refused)
            {
                return refused;
            }

            // Même verrou que l'écriture d'un morceau : le rendu ne part que d'un fichier qui ne bouge plus.
            if (!await AudioUploads.LockAsync(db, upload, cancellationToken))
            {
                return MontageErrors.NotFound;
            }

            if (upload.ReceivedBytes != upload.SizeBytes)
            {
                return "upload_incomplete";
            }

            assetId = asset.Id;
            db.AudioUploads.Remove(upload);
            await StartRenderAsync(
                task, new MontageRenderPayload(task.Id, upload.Id, upload.FileName, null), cancellationToken);
            return null;
        }, cancellationToken);
        return (error, assetId);
    }

    public Task<string?> DeliverAsync(
        SegmentActor actor, Guid id, Guid versionId, CancellationToken cancellationToken) =>
        ChangeAsync(actor, id, async (task, asset, _) =>
        {
            if (CannotWork(actor, task) is { } refused)
            {
                return refused;
            }

            if (task.DraftVersionId != versionId)
            {
                return MontageErrors.Changed;
            }

            var version = await db.AudioVersions.SingleAsync(v => v.Id == versionId, cancellationToken);
            version.DeliveredAt = timeProvider.GetUtcNow();
            task.DeliveredVersionId = version.Id;
            task.DraftVersionId = null;
            task.DraftFileVersionId = null;
            task.ReturnReason = null;
            task.Status = MontageStatus.Delivered;
            Log(AuditActions.MontageDelivered, task, asset, new { version.Number });
            await NotifyAsync(
                actor, task.RequestedById, NotificationType.MontageDelivered, task, asset, cancellationToken);
            return null;
        }, cancellationToken);

    public Task<string?> ReturnAsync(
        SegmentActor actor, Guid id, Guid versionId, string? reason, CancellationToken cancellationToken) =>
        ChangeAsync(actor, id, async (task, asset, seat) =>
        {
            if (seat != MontageSeat.Manager)
            {
                return MontageErrors.Forbidden;
            }

            var text = reason?.Trim() ?? string.Empty;
            if (text.Length is 0 or > MontageRules.MaxReasonLength)
            {
                return MontageErrors.Invalid;
            }

            if (task.Status != MontageStatus.Delivered || task.DeliveredVersionId != versionId)
            {
                return MontageErrors.Changed;
            }

            task.Status = MontageStatus.Returned;
            task.ReturnReason = text;
            Log(AuditActions.MontageReturned, task, asset, new { Reason = text });
            await NotifyAsync(
                actor, task.EditorId, NotificationType.MontageReturned, task, asset, cancellationToken);
            return null;
        }, cancellationToken);

    /// <summary>Retient la version rendue, avec les effets habituels d'un changement de version.</summary>
    public Task<string?> AcceptAsync(
        SegmentActor actor, Guid id, Guid versionId, CancellationToken cancellationToken) =>
        ChangeAsync(actor, id, async (task, asset, seat) =>
        {
            if (seat != MontageSeat.Manager)
            {
                return MontageErrors.Forbidden;
            }

            if (task.Status != MontageStatus.Delivered || task.DeliveredVersionId != versionId)
            {
                return MontageErrors.Changed;
            }

            var version = await db.AudioVersions.SingleAsync(v => v.Id == versionId, cancellationToken);
            asset.Retain(version);
            task.Status = MontageStatus.Accepted;
            task.ClosedAt = timeProvider.GetUtcNow();
            Log(AuditActions.MontageAccepted, task, asset, new { version.Number });
            await db.SaveChangesAsync(cancellationToken);
            await segments.SoundChangedAsync(actor, asset, cancellationToken);
            await NotifyAsync(
                actor, task.EditorId, NotificationType.MontageAccepted, task, asset, cancellationToken);
            return null;
        }, cancellationToken);

    public Task<string?> CancelAsync(SegmentActor actor, Guid id, CancellationToken cancellationToken) =>
        ChangeAsync(actor, id, async (task, asset, seat) =>
        {
            if (seat != MontageSeat.Manager)
            {
                return MontageErrors.Forbidden;
            }

            if (!MontageStatus.IsActive(task.Status))
            {
                return MontageErrors.Changed;
            }

            await CloseAsync(actor, task, asset, cancellationToken);
            return null;
        }, cancellationToken);

    /// <summary>Le son part à la corbeille : sa tâche n'a plus d'objet. Les droits sont contrôlés par la route.</summary>
    public async Task SoundRemovedAsync(SegmentActor actor, AudioAsset asset, CancellationToken cancellationToken)
    {
        // Verrouillées avant la lecture : une acceptation en cours se termine d'abord.
        await db.MontageTasks.Where(t => t.AssetId == asset.Id).ExecuteUpdateAsync(
            set => set.SetProperty(t => t.UpdatedAt, timeProvider.GetUtcNow()), cancellationToken);
        var tasks = await db.MontageTasks
            .Where(t => t.AssetId == asset.Id && MontageStatus.Active.Contains(t.Status))
            .ToListAsync(cancellationToken);
        foreach (var task in tasks)
        {
            await CloseAsync(actor, task, asset, cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);

        // Des brouillons seulement : les effacer avant la fin de la transaction ne coûte rien.
        _erased.ForEach(storage.DeleteDraft);
    }

    public async Task<(string? Error, Guid Id)> CommentAsync(
        SegmentActor actor, Guid id, Guid versionId, int? positionMs, string? text,
        CancellationToken cancellationToken)
    {
        Guid created = default;
        var error = await ChangeAsync(actor, id, async (task, asset, seat) =>
        {
            if (seat is not (MontageSeat.Manager or MontageSeat.Editor))
            {
                return MontageErrors.Forbidden;
            }

            if (!MontageStatus.IsActive(task.Status))
            {
                return MontageErrors.Changed;
            }

            // Un brouillon peut encore disparaître : on ne commente que le brut et ce qui a été rendu.
            var version = await db.AudioVersions.AsNoTracking().SingleOrDefaultAsync(
                v => v.Id == versionId && v.AssetId == asset.Id
                    && (v.Id == task.SourceVersionId || (v.MontageTaskId == task.Id && v.DeliveredAt != null)),
                cancellationToken);
            var content = text?.Trim() ?? string.Empty;
            if (version is null || content.Length is 0 or > MontageRules.MaxCommentLength
                || positionMs is < 0 || positionMs > version.DurationMs)
            {
                return MontageErrors.Invalid;
            }

            if (await db.MontageComments.CountAsync(c => c.TaskId == task.Id, cancellationToken)
                >= MontageRules.MaxComments)
            {
                return MontageErrors.Comments;
            }

            var comment = new MontageComment
            {
                StationId = task.StationId,
                TaskId = task.Id,
                AuthorId = actor.UserId,
                VersionId = version.Id,
                PositionMs = positionMs,
                Text = content,
            };
            db.MontageComments.Add(comment);
            created = comment.Id;
            return null;
        }, cancellationToken);
        return (error, created);
    }

    public Task<string?> DeleteCommentAsync(
        SegmentActor actor, Guid id, Guid commentId, CancellationToken cancellationToken) =>
        ChangeAsync(actor, id, async (task, _, seat) =>
        {
            if (seat is not (MontageSeat.Manager or MontageSeat.Editor) || !MontageStatus.IsActive(task.Status))
            {
                return MontageErrors.Forbidden;
            }

            var comment = await db.MontageComments.SingleOrDefaultAsync(
                c => c.Id == commentId && c.TaskId == task.Id && c.AuthorId == actor.UserId, cancellationToken);
            if (comment is null)
            {
                return MontageErrors.NotFound;
            }

            comment.DeletedAt = timeProvider.GetUtcNow();
            return null;
        }, cancellationToken);

    /// <summary>Monteurs à qui cette émission peut être confiée.</summary>
    public async Task<IReadOnlyList<AppUser>> EditorsAsync(Guid showId, CancellationToken cancellationToken) =>
        await db.Users.Include(u => u.Grants)
            .Where(u => u.IsActive
                && u.Grants.Any(g => (g.Role == Role.Editor && (g.ShowId == null || g.ShowId == showId))
                    || g.Role == Role.Admin))
            .OrderBy(u => u.Name).ThenBy(u => u.Id)
            .ToListAsync(cancellationToken);

    private async Task<string?> ChangeAsync(
        SegmentActor actor,
        Guid id,
        Func<MontageTask, AudioAsset, MontageSeat, Task<string?>> change,
        CancellationToken cancellationToken,
        bool takeable = false)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // La ligne reste verrouillée jusqu'à la fin : la lecture qui suit voit la décision précédente.
        await LockAsync(id, cancellationToken);
        var task = await db.MontageTasks.SingleOrDefaultAsync(t => t.Id == id, cancellationToken);
        var asset = task is null
            ? null
            : await db.AudioAssets.SingleOrDefaultAsync(a => a.Id == task.AssetId, cancellationToken);
        if (task is null || asset is null)
        {
            return MontageErrors.NotFound;
        }

        var seat = MontageAccess.SeatOf(actor.UserId, actor.Rights, task, asset);
        // Trop tard pour la prendre : le dire, plutôt que « introuvable ».
        if (seat == MontageSeat.None && !(takeable && task.OpenToAll && MontageStatus.IsActive(task.Status)
            && MontageAccess.CanMount(actor.Rights, task.ShowId)))
        {
            return MontageErrors.NotFound;
        }

        if (await change(task, asset, seat) is { } error)
        {
            return error;
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        _erased.ForEach(storage.DeleteDraft);
        return null;
    }

    private Task LockAsync(Guid id, CancellationToken cancellationToken) =>
        db.MontageTasks.Where(t => t.Id == id).ExecuteUpdateAsync(
            set => set.SetProperty(t => t.UpdatedAt, timeProvider.GetUtcNow()), cancellationToken);

    private static string? CannotWork(SegmentActor actor, MontageTask task) =>
        !MontageAccess.IsEditorOf(actor.UserId, actor.Rights, task) ? MontageErrors.Forbidden
        : !MontageStatus.IsWorkable(task.Status) ? MontageErrors.Changed
        : task.RenderStatus == MontageRenderStatus.Processing ? MontageErrors.Rendering
        : null;

    private async Task StartRenderAsync(
        MontageTask task, MontageRenderPayload payload, CancellationToken cancellationToken)
    {
        task.RenderStatus = MontageRenderStatus.Processing;
        task.RenderError = null;
        task.RenderFileId = payload.FileId;
        await db.SaveChangesAsync(cancellationToken);
        await queue.EnqueueAsync(
            MontageRender.Type, payload, task.StationId, maxAttempts: EditAudio.Attempts,
            cancellationToken: cancellationToken);
    }

    /// <summary>Un brouillon jamais rendu ne sert plus à personne. Ses fichiers partent avec la maintenance.</summary>
    private async Task DropDraftAsync(MontageTask task, CancellationToken cancellationToken)
    {
        var drafts = new[] { task.DraftVersionId, task.DraftFileVersionId };
        task.DraftVersionId = null;
        task.DraftFileVersionId = null;
        task.RenderFileId = null;
        task.RenderStatus = null;
        task.RenderError = null;
        await db.SaveChangesAsync(cancellationToken);
        _erased.AddRange(await db.AudioVersions.Where(v => drafts.Contains(v.Id) && v.DeliveredAt == null)
            .Select(v => v.FileId).ToListAsync(cancellationToken));
        await db.AudioVersions.Where(v => drafts.Contains(v.Id) && v.DeliveredAt == null)
            .ExecuteDeleteAsync(cancellationToken);
    }

    private async Task CloseAsync(
        SegmentActor actor, MontageTask task, AudioAsset asset, CancellationToken cancellationToken)
    {
        await DropDraftAsync(task, cancellationToken);
        task.Status = MontageStatus.Cancelled;
        task.ClosedAt = timeProvider.GetUtcNow();
        Log(AuditActions.MontageCancelled, task, asset);
        await NotifyAsync(actor, task.EditorId, NotificationType.MontageWithdrawn, task, asset, cancellationToken);
    }

    private async Task<(string? Error, string Instructions, DateTimeOffset DueAt)> CheckAsync(
        Guid showId, MontageOrder order, DateTimeOffset? currentDue, CancellationToken cancellationToken)
    {
        var instructions = order.Instructions?.Trim() ?? string.Empty;
        if (instructions.Length is 0 or > MontageRules.MaxInstructionsLength)
        {
            return (MontageErrors.Invalid, instructions, default);
        }

        var zone = await db.Stations.Select(s => s.TimeZone).SingleAsync(cancellationToken);
        var dueAt = StationClock.TryCreate(zone, timeProvider)!
            .Resolve(order.Date, new TimeOnly(order.Time.Hour, order.Time.Minute)).Utc;

        // Une échéance déjà passée reste si on n'y touche pas : on peut encore corriger les consignes.
        if (dueAt != currentDue && !MontageRules.IsValidDue(dueAt, timeProvider.GetUtcNow()))
        {
            return (MontageErrors.Due, instructions, default);
        }

        if (order.EditorId is { } editorId
            && (await EditorsAsync(showId, cancellationToken)).All(u => u.Id != editorId))
        {
            return (MontageErrors.Editor, instructions, default);
        }

        return (null, instructions, dueAt);
    }

    /// <summary>Au monteur désigné, sinon à tous ceux de l'émission.</summary>
    private async Task AnnounceAsync(
        SegmentActor actor, MontageTask task, AudioAsset asset, CancellationToken cancellationToken)
    {
        if (task.EditorId is { } editorId)
        {
            await NotifyAsync(actor, editorId, NotificationType.MontageAssigned, task, asset, cancellationToken);
            return;
        }

        foreach (var editor in await EditorsAsync(task.ShowId, cancellationToken))
        {
            // Les admins voient tout : seuls les monteurs sont sollicités.
            if (editor.Grants.Any(g => g.Role == Role.Editor && (g.ShowId == null || g.ShowId == task.ShowId)))
            {
                await NotifyAsync(
                    actor, editor.Id, NotificationType.MontageOffered, task, asset, cancellationToken);
            }
        }
    }

    private async Task NotifyAsync(
        SegmentActor actor, Guid? userId, string type, MontageTask task, AudioAsset asset,
        CancellationToken cancellationToken)
    {
        if (userId is not null && userId != actor.UserId
            && await db.Users.SingleOrDefaultAsync(u => u.Id == userId && u.IsActive, cancellationToken) is { } user)
        {
            var data = await MontageNotice.DataAsync(db, timeProvider, task, asset.Title, cancellationToken);
            await notifications.NotifyAsync(user, type, data, cancellationToken);
        }
    }

    private void Log(string action, MontageTask task, AudioAsset asset, object? after = null) =>
        audit.Add(task.StationId, action, Entity, task.Id, asset.Title, after: after);

    private static Task<string?> Done(string? error) => Task.FromResult(error);
}

/// <summary>Valeurs d'un texte de notification.</summary>
internal static class MontageNotice
{
    public static async Task<Dictionary<string, string>> DataAsync(
        PortalDbContext db, TimeProvider timeProvider, MontageTask task, string title,
        CancellationToken cancellationToken) => new()
        {
            ["title"] = title,
            ["show"] = await db.Shows.IgnoreQueryFilters().Where(s => s.Id == task.ShowId).Select(s => s.Name)
                .SingleAsync(cancellationToken),
            ["date"] = await db.LocalDateAsync(timeProvider, task.DueAt, cancellationToken),
            ["reason"] = (task.ReturnReason ?? string.Empty).ReplaceLineEndings(" "),
        };

}
