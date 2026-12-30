using System.Security.Cryptography;
using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Audit;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Audio;

public enum UploadError
{
    Invalid,
    TooLarge,
    StorageFull,

    /// <summary>Le morceau ne commence pas là où l'envoi s'est arrêté.</summary>
    OffsetMismatch,

    /// <summary>Morceau abîmé en route : à renvoyer.</summary>
    ChunkCorrupted,

    Incomplete,

    /// <summary>L'envoi a été clos ou abandonné entre-temps.</summary>
    Closed,
}

/// <summary>Où va le son envoyé : une émission ou une campagne, jamais les deux.</summary>
public readonly record struct UploadTarget(
    Guid? ShowId, Guid? CampaignId, bool IsJingle = false, bool IsRecording = false, Guid? MontageTaskId = null,
    Guid? RecordingPartId = null);

/// <summary>Qui envoie : une personne ou un appareil du studio, jamais les deux.</summary>
public readonly record struct UploadOwner(Guid? UserId, Guid? DeviceId = null);

/// <summary>Envoi par morceaux avec reprise. Les droits de l'appelant sont contrôlés par la route.</summary>
public sealed class AudioUploads(
    PortalDbContext db,
    AudioStorage storage,
    AuditLog audit,
    JobQueue queue,
    TimeProvider timeProvider)
{
    /// <summary>
    /// Reprend l'envoi du même fichier s'il existe, sinon en ouvre un. Un appareil reprend aussi celui d'un autre :
    /// une nouvelle association change son identifiant.
    /// </summary>
    public async Task<(UploadError? Error, AudioUpload? Upload)> StartAsync(
        Guid stationId,
        UploadOwner owner,
        UploadTarget target,
        string fileName,
        long size,
        string fingerprint,
        CancellationToken cancellationToken)
    {
        if (!IsFileName(fileName) || size <= 0 || !IsSha256(fingerprint))
        {
            return (UploadError.Invalid, null);
        }

        if (size > AudioRules.MaxSizeBytes)
        {
            return (UploadError.TooLarge, null);
        }

        fingerprint = fingerprint.ToLowerInvariant();
        var existing = await db.AudioUploads.FirstOrDefaultAsync(
            u => u.OwnerId == owner.UserId && u.ShowId == target.ShowId && u.CampaignId == target.CampaignId
                && u.IsJingle == target.IsJingle && u.IsRecording == target.IsRecording
                && u.MontageTaskId == target.MontageTaskId && u.RecordingPartId == target.RecordingPartId
                && u.Fingerprint == fingerprint && u.SizeBytes == size,
            cancellationToken);
        if (existing is not null)
        {
            existing.FileName = fileName;
            existing.DeviceId = owner.DeviceId;
            await db.SaveChangesAsync(cancellationToken);
            return (null, existing);
        }

        // Sans quota par personne, c'est la place libre qui protège le serveur.
        if (storage.Space().Free - size < AudioRules.ReservedDiskBytes)
        {
            return (UploadError.StorageFull, null);
        }

        var upload = new AudioUpload
        {
            StationId = stationId,
            OwnerId = owner.UserId,
            DeviceId = owner.DeviceId,
            ShowId = target.ShowId,
            CampaignId = target.CampaignId,
            IsJingle = target.IsJingle,
            IsRecording = target.IsRecording,
            MontageTaskId = target.MontageTaskId,
            RecordingPartId = target.RecordingPartId,
            FileName = fileName,
            SizeBytes = size,
            Fingerprint = fingerprint,
        };
        db.AudioUploads.Add(upload);
        await db.SaveChangesAsync(cancellationToken);
        return (null, upload);
    }

    public async Task<(UploadError? Error, long Received)> WriteAsync(
        AudioUpload upload,
        long offset,
        ReadOnlyMemory<byte> chunk,
        string hash,
        CancellationToken cancellationToken)
    {
        // Le corps de la requête a pu mettre du temps à arriver : l'envoi est relu sous verrou, gardé jusqu'à
        // l'enregistrement. Une clôture attend l'écriture en cours, et inversement.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockAsync(upload, cancellationToken))
        {
            return (UploadError.Closed, 0);
        }

        if (offset != upload.ReceivedBytes)
        {
            return (UploadError.OffsetMismatch, upload.ReceivedBytes);
        }

        if (chunk.Length == 0 || offset + chunk.Length > upload.SizeBytes)
        {
            return (UploadError.Invalid, upload.ReceivedBytes);
        }

        if (!Convert.ToHexStringLower(SHA256.HashData(chunk.Span))
            .Equals(hash, StringComparison.OrdinalIgnoreCase))
        {
            return (UploadError.ChunkCorrupted, upload.ReceivedBytes);
        }

        // Plusieurs envois ouverts ensemble ont tous passé le contrôle du début : la réserve se vérifie ici.
        if (storage.Space().Free - chunk.Length < AudioRules.ReservedDiskBytes)
        {
            return (UploadError.StorageFull, upload.ReceivedBytes);
        }

        try
        {
            // Accès exclusif : deux envois du même morceau ne s'entremêlent pas.
            await using var file = new FileStream(
                storage.OriginalPath(upload.Id), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
            if (file.Length < offset)
            {
                // Fichier perdu : l'envoi repart de ce qui est vraiment là.
                upload.ReceivedBytes = file.Length;
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return (UploadError.OffsetMismatch, upload.ReceivedBytes);
            }

            file.SetLength(offset);
            file.Position = offset;
            await file.WriteAsync(chunk, cancellationToken);
            await file.FlushAsync(cancellationToken);
            upload.ReceivedBytes = offset + chunk.Length;
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return (null, upload.ReceivedBytes);
        }
        catch (IOException)
        {
            return (UploadError.OffsetMismatch, upload.ReceivedBytes);
        }
    }

    /// <summary>Crée le son et sa première version, puis demande l'analyse.</summary>
    /// <param name="attach">Rattache le son dans la même transaction. Faux : la cible n'en veut plus.</param>
    public async Task<(UploadError? Error, AudioAsset? Asset)> CompleteAsync(
        AudioUpload upload, CancellationToken cancellationToken,
        Func<AudioAsset, CancellationToken, Task<bool>>? attach = null)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockAsync(upload, cancellationToken))
        {
            return (UploadError.Closed, null);
        }

        if (upload.ReceivedBytes != upload.SizeBytes)
        {
            return (UploadError.Incomplete, null);
        }

        // Un spot n'a ni émission ni péremption : sa validité est celle de sa campagne.
        var validity = upload.ShowId is { } showId
            ? await db.Shows.IgnoreQueryFilters().Where(s => s.Id == showId)
                .Select(s => s.ValidityHours).SingleAsync(cancellationToken)
            : null;
        var asset = new AudioAsset
        {
            StationId = upload.StationId,
            OwnerId = upload.OwnerId,
            DeviceId = upload.DeviceId,
            ShowId = upload.ShowId,
            Kind = upload.IsJingle ? AudioKind.Jingle
                : upload.RecordingPartId is not null ? AudioKind.Recorded
                : upload.CampaignId is null ? AudioKind.Segment : AudioKind.Spot,
            Title = AudioRules.TitleFrom(upload.FileName),
            ExpiresAt = validity is { } hours ? timeProvider.GetUtcNow().AddHours(hours) : null,
        };

        // Le fichier garde son nom : aucun déplacement qui pourrait échouer à moitié.
        var version = new AudioVersion
        {
            AssetId = asset.Id,
            Number = 1,
            Origin = upload.IsRecording ? AudioOrigin.Recording : AudioOrigin.Upload,
            FileId = upload.Id,
            OriginalName = upload.FileName,
            SizeBytes = upload.SizeBytes,
        };
        asset.Versions.Add(version);

        db.AudioAssets.Add(asset);
        if (attach is not null && !await attach(asset, cancellationToken))
        {
            return (UploadError.Closed, null);
        }

        db.AudioUploads.Remove(upload);
        audit.Add(asset.StationId, AuditActions.AudioUploaded, "audio", asset.Id, asset.Title,
            after: new { asset.ShowId, version.OriginalName, version.SizeBytes });
        if (upload.CampaignId is { } campaignId)
        {
            var spot = new Spot
            {
                StationId = upload.StationId,
                CampaignId = campaignId,
                AudioAssetId = asset.Id,
                SubmittedById = upload.OwnerId!.Value,
            };
            db.Spots.Add(spot);
            audit.Add(asset.StationId, AuditActions.SpotAdded, "spot", spot.Id, asset.Title,
                after: new { CampaignId = campaignId });
        }

        await db.SaveChangesAsync(cancellationToken);
        await queue.EnqueueAsync(
            AnalyzeAudio.Type,
            new AnalyzeAudioPayload(version.Id),
            asset.StationId,
            dedupKey: $"{AnalyzeAudio.Type}:{version.Id}",
            cancellationToken: cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (null, asset);
    }

    public async Task AbortAsync(AudioUpload upload, CancellationToken cancellationToken)
    {
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            // Déjà clos : le fichier appartient à un son, il reste.
            if (!await LockAsync(upload, cancellationToken))
            {
                return;
            }

            db.AudioUploads.Remove(upload);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        storage.Delete(upload.Id);
    }

    /// <summary>
    /// Verrouille la ligne d'envoi jusqu'à la fin de la transaction en cours et la relit. Faux : elle n'existe
    /// plus.
    /// </summary>
    internal static async Task<bool> LockAsync(
        PortalDbContext db, AudioUpload upload, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM audio_upload WHERE id = {upload.Id} FOR UPDATE", cancellationToken);
        await db.Entry(upload).ReloadAsync(cancellationToken);
        return db.Entry(upload).State != EntityState.Detached;
    }

    private Task<bool> LockAsync(AudioUpload upload, CancellationToken cancellationToken) =>
        LockAsync(db, upload, cancellationToken);

    /// <summary>Corbeille : les fichiers restent, un passage passé peut y renvoyer.</summary>
    public async Task DeleteAsync(AudioAsset asset, CancellationToken cancellationToken)
    {
        asset.DeletedAt = timeProvider.GetUtcNow();
        audit.Add(asset.StationId, AuditActions.AudioDeleted, "audio", asset.Id, asset.Title,
            before: new { asset.ShowId, asset.Status });
        await db.SaveChangesAsync(cancellationToken);
    }

    internal static bool IsFileName(string value) =>
        value.Trim().Length > 0 && value.Length <= AudioRules.MaxFileNameLength && !value.Any(char.IsControl);

    internal static bool IsSha256(string value) => value.Length == 64 && value.All(char.IsAsciiHexDigit);
}
