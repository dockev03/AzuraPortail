using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Audit;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Audio;

public enum EditError
{
    NotReady,
    Invalid,
    Running,
    StorageFull,
}

/// <summary>Demandes de découpe (CHR-08). Les droits sont contrôlés par la route, selon le genre de son.</summary>
public sealed class AudioEdits(PortalDbContext db, AudioStorage storage, JobQueue queue, AuditLog audit)
{
    public async Task<EditError?> RequestAsync(AudioAsset asset, AudioEdit edit, CancellationToken cancellationToken)
    {
        if (asset.Status != AudioStatus.Ready
            || await OriginalAsync(asset, cancellationToken) is not { DurationMs: { } duration })
        {
            return EditError.NotReady;
        }

        if (!edit.IsValidFor(duration))
        {
            return EditError.Invalid;
        }

        if (storage.Space().Free - (edit.DurationMs / 1000 * CorrectAudio.MaxBytesPerSecond)
            < AudioRules.ReservedDiskBytes)
        {
            return EditError.StorageFull;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Une seule à la fois, même demandée depuis deux écrans.
        if (await db.AudioAssets
            .Where(a => a.Id == asset.Id && a.EditStatus != AudioEditStatus.Rendering)
            .ExecuteUpdateAsync(
                set => set.SetProperty(a => a.EditStatus, AudioEditStatus.Rendering), cancellationToken) == 0)
        {
            return EditError.Running;
        }

        audit.Add(asset.StationId, AuditActions.AudioEdited, "audio", asset.Id, asset.Title, after: edit);
        await db.SaveChangesAsync(cancellationToken);
        await queue.EnqueueAsync(
            EditAudio.Type,
            new EditAudioPayload(asset.Id, Guid.CreateVersion7(), edit),
            asset.StationId,
            maxAttempts: EditAudio.Attempts,
            cancellationToken: cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>
    /// Fichier de la forme d'onde fine de l'original. Nul : pas encore là, le worker est prévenu et l'écran se
    /// contente en attendant de la forme d'onde ordinaire.
    /// </summary>
    public async Task<string?> PeaksAsync(AudioAsset asset, CancellationToken cancellationToken)
    {
        if (await OriginalAsync(asset, cancellationToken) is not { } original)
        {
            return null;
        }

        var path = storage.PeaksPath(original.FileId);
        if (File.Exists(path))
        {
            return path;
        }

        await queue.EnqueueAsync(
            BuildPeaks.Type,
            new BuildPeaksPayload(original.FileId),
            asset.StationId,
            dedupKey: $"{BuildPeaks.Type}:{original.FileId}",
            maxAttempts: EditAudio.Attempts,
            cancellationToken: cancellationToken);
        return null;
    }

    private Task<AudioVersion?> OriginalAsync(AudioAsset asset, CancellationToken cancellationToken) =>
        db.AudioVersions.AsNoTracking().SingleOrDefaultAsync(
            v => v.AssetId == asset.Id && v.Number == 1, cancellationToken);
}
