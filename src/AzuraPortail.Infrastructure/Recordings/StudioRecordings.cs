using System.Security.Cryptography;
using System.Text.Json;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Music;
using AzuraPortail.Core.Recordings;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Notifications;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AzuraPortail.Infrastructure.Recordings;

/// <summary>L'appareil associé qui appelle.</summary>
public readonly record struct StudioCaller(Guid DeviceId, Guid StationId);

public sealed record DeclaredTrackInput(int OffsetMs, string Title, string? Artist, int? DurationMs, string? Isrc);

/// <param name="DurationMs">Mesurée par le studio : borne les titres. Celle qui compte vient de l'analyse.</param>
public sealed record DeclaredPart(
    Guid PartId, int Position, string FileName, long Size, string Sha256, int DurationMs, bool AdBreakAfter,
    IReadOnlyList<DeclaredTrackInput> Tracks);

/// <param name="Title">Nul : le nom de l'émission.</param>
public sealed record RecordingDeclaration(
    DateOnly Date, Guid BlockKey, string? Title, IReadOnlyList<DeclaredPart> Parts)
{
    /// <summary>Bornes d'un dépôt (PAD-01). Nul : tout est bon. Les textes trop longs sont déjà coupés.</summary>
    public UploadError? Check()
    {
        if (Parts.Count is 0 or > RecordingRules.MaxParts || Title?.Length > RecordingRules.MaxTitleLength
            || !Parts.Select(p => p.Position).Order().SequenceEqual(Enumerable.Range(0, Parts.Count))
            || Parts.Any(p => p.PartId == Guid.Empty) || Parts.DistinctBy(p => p.PartId).Count() != Parts.Count
            || !Parts.All(IsValid))
        {
            return UploadError.Invalid;
        }

        return Parts.Any(p => p.Size > AudioRules.MaxSizeBytes) ? UploadError.TooLarge : null;
    }

    /// <summary>Reconnaît un renvoi identique. L'ordre d'écriture des parties ne compte pas.</summary>
    public string Hash() => Convert.ToHexStringLower(SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(this with { Parts = [.. Parts.OrderBy(p => p.Position)] })));

    private static bool IsValid(DeclaredPart part) =>
        AudioUploads.IsFileName(part.FileName) && AudioUploads.IsSha256(part.Sha256) && part.Size > 0
        && part.DurationMs > 0 && part.DurationMs <= AudioRules.MaxDuration.TotalMilliseconds
        && part.Tracks.Count <= RecordingRules.MaxTracks
        && part.Tracks.All(t => t.Title.Length > 0 && t.OffsetMs >= 0 && t.OffsetMs < part.DurationMs
            && t.DurationMs is null or > 0);
}

/// <param name="Received">Octets reçus. Égal à <paramref name="Size"/> : rien à envoyer, la clôture répond aussitôt.</param>
public sealed record PartUpload(long Size, long Received);

/// <summary>
/// Émissions enregistrées reçues d'AntennaLive (PAD-03). Un appareil n'a pas de rôle : associé, il peut déposer pour
/// tout créneau « enregistré », et ne touche jamais à une émission déposée dans le portail, sauf à la remplacer en la
/// nommant. Une émission est reconnue par station, pas par appareil : une nouvelle association ne perd rien.
/// </summary>
public sealed class StudioRecordings(
    PortalDbContext db, RecordingService recordings, AudioUploads uploads, AudioStorage storage,
    NotificationService notifications, AuditLog audit, TimeProvider time)
{
    public Task<IReadOnlyList<RecordingListItem>> ListAsync(CancellationToken cancellationToken) =>
        recordings.ListAsync(_ => true, _ => true, cancellationToken);

    public async Task<(RecordingDetail Detail, IReadOnlyDictionary<Guid, long> Sizes)?> GetAsync(
        StudioCaller caller, Guid id, CancellationToken cancellationToken)
    {
        var recording = await db.Recordings.AsNoTracking().Include(r => r.Parts).ThenInclude(p => p.Tracks)
            .AsSplitQuery().SingleOrDefaultAsync(
                r => r.Id == id && r.StationId == caller.StationId && r.DeclaredHash != null, cancellationToken);
        return recording is null ? null
            : (await recordings.DetailAsync(recording, canWrite: true, cancellationToken),
                recording.Parts.Where(p => p.DeclaredSize is not null)
                    .ToDictionary(p => p.Id, p => p.DeclaredSize!.Value));
    }

    /// <summary>Déclare ou redéclare une émission.</summary>
    /// <param name="replaces">Émission déjà déposée sur ce créneau, à remplacer.</param>
    /// <returns><c>TakenBy</c> : l'émission qui occupe déjà le créneau.</returns>
    public async Task<(string? Error, Guid? TakenBy)> DeclareAsync(
        StudioCaller caller, Guid id, RecordingDeclaration declaration, Guid? replaces,
        CancellationToken cancellationToken)
    {
        try
        {
            return await StoreAsync(caller, id, declaration, replaces, cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
        })
        {
            // Quelqu'un vient de déposer dans le portail pour le même créneau.
            db.ChangeTracker.Clear();
            var taken = await OccupantAsync(declaration, cancellationToken);
            return (taken is null ? RecordingErrors.Invalid : RecordingErrors.Exists, taken?.Id);
        }
    }

    private async Task<(string? Error, Guid? TakenBy)> StoreAsync(
        StudioCaller caller, Guid id, RecordingDeclaration declaration, Guid? replaces,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Le plan d'abord, comme partout. Met aussi en file deux déclarations simultanées.
        await using var scope = await PlayoutLock.TakeAsync(db, caller.StationId, cancellationToken);
        var recording = await recordings.LockAsync(id, cancellationToken);
        var hash = declaration.Hash();
        if (recording is not null)
        {
            if (recording.DeclaredHash is null || recording.StationId != caller.StationId)
            {
                return (RecordingErrors.Exists, recording.Id);
            }

            if (recording.DeclaredHash == hash)
            {
                return (null, null); // Renvoi : rien ne change, même figée.
            }

            if (recording.Date != declaration.Date || recording.BlockKey != declaration.BlockKey)
            {
                return (RecordingErrors.Invalid, null);
            }

            if (await recordings.ClosedAsync(recording, allowGone: false, cancellationToken) is { } closed)
            {
                return (closed, null);
            }

            var changed = await ApplyAsync(recording, declaration, hash, cancellationToken);
            if (changed is null)
            {
                return (RecordingErrors.Invalid, null);
            }

            recordings.Changed(recording, new { recording.Title, Parts = declaration.Parts.Count });
            await recordings.CommitAsync(transaction, changed, cancellationToken);
            return (null, null);
        }

        var slot = (await recordings.SlotsAsync(cancellationToken))
            .FirstOrDefault(s => s.Date == declaration.Date && s.BlockKey == declaration.BlockKey);
        if (slot is null)
        {
            return (RecordingErrors.NotFound, null);
        }

        var show = await db.Shows.AsNoTracking().SingleOrDefaultAsync(s => s.Id == slot.ShowId, cancellationToken);
        if (show is not { IsActive: true })
        {
            return (RecordingErrors.ShowInactive, null);
        }

        if (RecordingRules.IsFrozen(slot.Start, time.GetUtcNow()))
        {
            return (RecordingErrors.Frozen, null);
        }

        List<Guid> files = [];
        string? previous = null;
        if (await OccupantAsync(declaration, cancellationToken) is { } occupant)
        {
            if (occupant.Id != replaces)
            {
                return (RecordingErrors.Exists, occupant.Id);
            }

            if (await recordings.LockAsync(occupant.Id, cancellationToken) is { } old)
            {
                (var refused, files) = await recordings.RemoveAsync(old, cancellationToken);
                if (refused is not null)
                {
                    return (refused, null);
                }

                previous = old.Title;
                await db.SaveChangesAsync(cancellationToken);
            }
        }

        recording = new Recording
        {
            Id = id,
            StationId = caller.StationId,
            ShowId = show.Id,
            Date = slot.Date,
            BlockKey = slot.BlockKey,
            Title = show.Name,
            StartsAt = slot.Start.ToUniversalTime(),
            DurationMinutes = (int)(slot.End - slot.Start).TotalMinutes,
        };
        db.Recordings.Add(recording);
        if (await ApplyAsync(recording, declaration, hash, cancellationToken) is null)
        {
            return (RecordingErrors.Invalid, null);
        }

        audit.Add(recording.StationId, AuditActions.RecordingCreated, "recording", id, recording.Title,
            after: new { recording.ShowId, recording.Date, recording.StartsAt, Parts = declaration.Parts.Count, Replaces = previous });
        await db.SaveChangesAsync(cancellationToken);
        var data = new Dictionary<string, string>
        {
            ["label"] = recording.Title,
            ["show"] = show.Name,
            ["date"] = await db.LocalDateAsync(time, recording.StartsAt, cancellationToken),
        };
        if (previous is not null)
        {
            data["previous"] = previous;
        }

        await SendRecordings.NotifyAsync(
            db, notifications, recording,
            previous is null ? NotificationType.RecordingReceived : NotificationType.RecordingReplaced, data,
            cancellationToken);
        await recordings.CommitAsync(transaction, files, cancellationToken);
        return (null, null);
    }

    /// <summary>
    /// Met l'émission à l'état déclaré. Une partie dont le fichier n'a pas changé garde ce qui est reçu ; un fichier
    /// remplacé dans le portail repart du studio. Rend les envois à effacer, nul si une partie est prise ailleurs.
    /// </summary>
    private async Task<List<Guid>?> ApplyAsync(
        Recording recording, RecordingDeclaration declaration, string hash, CancellationToken cancellationToken)
    {
        var ids = declaration.Parts.Select(p => p.PartId).ToList();
        if (await db.RecordingParts.AnyAsync(
            p => ids.Contains(p.Id) && p.RecordingId != recording.Id, cancellationToken))
        {
            return null;
        }

        if (declaration.Title is { } title)
        {
            recording.Title = title;
        }

        recording.DeclaredHash = hash;
        var gone = recording.Parts.Where(p => !ids.Contains(p.Id)).ToList();
        var assetIds = recording.Parts.Select(p => p.AudioAssetId).OfType<Guid>().ToList();
        var byHand = (await db.AudioAssets.Where(a => assetIds.Contains(a.Id) && a.DeviceId == null)
            .Select(a => a.Id).ToListAsync(cancellationToken)).ToHashSet();
        var stale = recording.Parts.Where(p => declaration.Parts.Any(d => d.PartId == p.Id
            && (d.Sha256 != p.DeclaredSha256 || d.Size != p.DeclaredSize
                || (p.AudioAssetId is { } asset && byHand.Contains(asset))))).ToList();
        var files = await recordings.DiscardAsync([.. gone, .. stale], cancellationToken);
        stale.ForEach(p => p.AudioAssetId = null);
        foreach (var part in gone)
        {
            recording.Parts.Remove(part);
            db.RecordingParts.Remove(part);
        }

        await db.RecordingTracks.Where(t => ids.Contains(t.PartId)).ExecuteDeleteAsync(cancellationToken);
        foreach (var declared in declaration.Parts)
        {
            var part = recording.Parts.Find(p => p.Id == declared.PartId);
            if (part is null)
            {
                part = new RecordingPart
                {
                    Id = declared.PartId,
                    StationId = recording.StationId,
                    RecordingId = recording.Id,
                    Position = declared.Position,
                };
                db.RecordingParts.Add(part);
            }

            part.Position = declared.Position;
            part.AdBreakAfter = declared.AdBreakAfter;
            part.DeclaredSha256 = declared.Sha256;
            part.DeclaredSize = declared.Size;
            part.DeclaredName = declared.FileName;
            db.RecordingTracks.AddRange(declared.Tracks.Select(t => new RecordingTrack
            {
                PartId = part.Id,
                OffsetMs = t.OffsetMs,
                Title = t.Title,
                Artist = t.Artist,
                DurationMs = t.DurationMs,
                Isrc = MusicRules.NormalizeIsrc(t.Isrc),
            }));
        }

        return files;
    }

    /// <summary>Abandonne une émission venue du studio.</summary>
    public async Task<string?> DeleteAsync(StudioCaller caller, Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await using var scope = await PlayoutLock.TakeAsync(db, caller.StationId, cancellationToken);
        var (error, recording) = await OwnAsync(caller, id, cancellationToken);
        error ??= await recordings.ClosedAsync(recording!, allowGone: true, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        (error, var files) = await recordings.RemoveAsync(recording!, cancellationToken);
        if (error is null)
        {
            await recordings.CommitAsync(transaction, files, cancellationToken);
        }

        return error;
    }

    /// <summary>Ouvre ou reprend l'envoi d'une partie.</summary>
    public async Task<(string? Error, UploadError? Refused, PartUpload? Upload)> StartAsync(
        StudioCaller caller, Guid id, Guid partId, CancellationToken cancellationToken)
    {
        // Verrou : deux demandes ensemble n'ouvrent pas deux envois.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var (error, recording) = await OwnAsync(caller, id, cancellationToken);
        if (error is not null)
        {
            return (error, null, null);
        }

        if (Declared(recording!, partId) is not { } part)
        {
            return (RecordingErrors.NotFound, null, null);
        }

        if (await HasSoundAsync(part, cancellationToken))
        {
            return (null, null, new(part.DeclaredSize!.Value, part.DeclaredSize.Value));
        }

        if (await recordings.ClosedAsync(recording!, allowGone: false, cancellationToken) is { } closed)
        {
            return (closed, null, null);
        }

        var (refused, upload) = await uploads.StartAsync(
            caller.StationId, new(null, caller.DeviceId), new(null, null, RecordingPartId: part.Id),
            part.DeclaredName!, part.DeclaredSize!.Value, part.DeclaredSha256!, cancellationToken);
        if (refused is not null)
        {
            return (null, refused, null);
        }

        await transaction.CommitAsync(cancellationToken);
        return (null, null, new(upload!.SizeBytes, upload.ReceivedBytes));
    }

    /// <summary>L'envoi en cours d'une partie, nul s'il n'y en a pas.</summary>
    public async Task<AudioUpload?> FindUploadAsync(
        StudioCaller caller, Guid id, Guid partId, CancellationToken cancellationToken) =>
        await db.Recordings.AnyAsync(
            r => r.Id == id && r.StationId == caller.StationId && r.DeclaredHash != null
                && r.Parts.Any(p => p.Id == partId), cancellationToken)
            ? await db.AudioUploads.SingleOrDefaultAsync(
                u => u.RecordingPartId == partId && u.DeviceId != null, cancellationToken)
            : null;

    /// <summary>
    /// Vérifie le fichier entier puis en fait le son de la partie. Déjà fait, ou remplacé à la main entre-temps :
    /// réussi, la réponse d'avant a pu se perdre.
    /// </summary>
    /// <returns><c>Mismatch</c> : ce n'est pas le fichier déclaré, l'envoi est effacé.</returns>
    public async Task<(string? Error, UploadError? Refused, bool Mismatch)> CompleteAsync(
        StudioCaller caller, Guid id, Guid partId, CancellationToken cancellationToken)
    {
        var recording = await db.Recordings.AsNoTracking().Include(r => r.Parts).SingleOrDefaultAsync(
            r => r.Id == id && r.StationId == caller.StationId && r.DeclaredHash != null, cancellationToken);
        if (recording is null || Declared(recording, partId) is not { } part)
        {
            return (RecordingErrors.NotFound, null, false);
        }

        var upload = await FindUploadAsync(caller, id, partId, cancellationToken);
        if (await HasSoundAsync(part, cancellationToken))
        {
            if (upload is not null)
            {
                await uploads.AbortAsync(upload, cancellationToken);
            }

            return (null, null, false);
        }

        if (upload is null)
        {
            // Refusé à l'analyse : l'envoi, lui, était bien terminé.
            return (part.AudioAssetId is null ? RecordingErrors.NotFound : null, null, false);
        }

        if (await recordings.ClosedAsync(recording, allowGone: false, cancellationToken) is { } closed)
        {
            return (closed, null, false);
        }

        if (upload.ReceivedBytes != upload.SizeBytes)
        {
            return (null, UploadError.Incomplete, false);
        }

        // Complet, il n'accepte plus de morceau : le fichier ne bouge plus.
        if (!await IsDeclaredFileAsync(upload, cancellationToken))
        {
            await uploads.AbortAsync(upload, cancellationToken);
            return (null, null, true);
        }

        var (error, _) = await uploads.CompleteAsync(upload, cancellationToken, async (sound, token) =>
        {
            if (await recordings.LockAsync(id, token) is not { } locked || Declared(locked, partId) is not { } target
                || target.DeclaredSha256 != upload.Fingerprint
                || await recordings.ClosedAsync(locked, allowGone: false, token) is not null)
            {
                return false;
            }

            await recordings.AttachAsync(locked, target, sound, token);
            return true;
        });
        return error == UploadError.Closed ? (RecordingErrors.NotFound, null, false) : (null, error, false);
    }

    private async Task<bool> IsDeclaredFileAsync(AudioUpload upload, CancellationToken cancellationToken)
    {
        try
        {
            return await AnalyzeAudio.HashAsync(storage.OriginalPath(upload.Id), cancellationToken) == upload.Fingerprint;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
    }

    private static RecordingPart? Declared(Recording recording, Guid partId) =>
        recording.Parts.Find(p => p.Id == partId && p.DeclaredSha256 is not null);

    /// <summary>La partie a son fichier, du studio ou du portail. Refusé à l'analyse, il peut être renvoyé.</summary>
    private Task<bool> HasSoundAsync(RecordingPart part, CancellationToken cancellationToken) =>
        db.AudioAssets.AnyAsync(
            a => a.Id == part.AudioAssetId && a.Status != AudioStatus.Rejected, cancellationToken);

    private Task<Recording?> OccupantAsync(RecordingDeclaration declaration, CancellationToken cancellationToken) =>
        db.Recordings.AsNoTracking().SingleOrDefaultAsync(
            r => r.Date == declaration.Date && r.BlockKey == declaration.BlockKey, cancellationToken);

    /// <summary>Verrouille une émission du studio. Déposée dans le portail : introuvable.</summary>
    private async Task<(string? Error, Recording? Recording)> OwnAsync(
        StudioCaller caller, Guid id, CancellationToken cancellationToken) =>
        await recordings.LockAsync(id, cancellationToken) is { DeclaredHash: not null } recording
            && recording.StationId == caller.StationId
                ? (null, recording)
                : (RecordingErrors.NotFound, null);
}
