using AzuraPortail.Core.Audio;
using AzuraPortail.Infrastructure.Ads;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Audio;

/// <param name="VersionId">Version envoyée, à corriger.</param>
/// <param name="FileId">Fichier à écrire : le même à chaque tentative, pour ne rien laisser derrière.</param>
public sealed record CorrectAudioPayload(Guid VersionId, Guid FileId);

/// <summary>Fabrique la version corrigée et la retient d'office (CHR-06). En échec, l'original reste retenu.</summary>
public sealed class CorrectAudio(
    PortalDbContext db, AudioStorage storage, AudioProbe probe, AudioSlots slots, AdNotifications ads)
    : IJobHandler
{
    public const string Type = "audio.correct";

    /// <summary>44,1 kHz, stéréo, 16 bits : le FLAC est toujours plus petit.</summary>
    internal const long MaxBytesPerSecond = 44_100 * 2 * 2;

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        var payload = job.ReadPayload<CorrectAudioPayload>();
        var source = await db.AudioVersions.SingleOrDefaultAsync(v => v.Id == payload.VersionId, cancellationToken);
        var asset = source is null
            ? null
            : await db.AudioAssets.SingleOrDefaultAsync(a => a.Id == source.AssetId, cancellationToken);
        if (source?.Measure() is not { } original || asset is not { Status: AudioStatus.Processing })
        {
            return;
        }

        try
        {
            var station = await db.Stations.AsNoTracking()
                .SingleAsync(s => s.Id == asset.StationId, cancellationToken);
            await CorrectAsync(asset, source, original, station.Loudness, payload.FileId, cancellationToken);
        }
        catch (Exception) when (job.Attempts >= job.MaxAttempts && !cancellationToken.IsCancellationRequested)
        {
            // Dernière tentative : le son part tel qu'il a été envoyé plutôt que pas du tout.
            db.ChangeTracker.Clear();
            await db.AudioAssets.Where(a => a.Id == asset.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.Status, AudioStatus.Ready), cancellationToken);
            storage.DeleteCorrected(payload.FileId);
            asset.Status = AudioStatus.Ready;
            await ads.SoundReadyAsync(asset, cancellationToken);
            throw;
        }
    }

    private async Task CorrectAsync(
        AudioAsset asset,
        AudioVersion source,
        AudioMeasure original,
        LoudnessTarget target,
        Guid fileId,
        CancellationToken cancellationToken)
    {
        // La cible a pu changer depuis l'analyse.
        if (AudioCorrection.For(original, target) is { } correction)
        {
            if (storage.Space().Free - (original.DurationMs / 1000 * MaxBytesPerSecond) < AudioRules.ReservedDiskBytes)
            {
                throw new IOException("Place insuffisante pour la version corrigée.");
            }

            var output = storage.CorrectedPath(fileId);
            AudioMeasure measure;
            await slots.Semaphore.WaitAsync(cancellationToken);
            try
            {
                measure = await probe.CorrectAsync(
                    storage.SourcePath(source), original, correction, target, output, storage.PreviewPath(fileId),
                    null, cancellationToken);
            }
            finally
            {
                slots.Semaphore.Release();
            }

            var version = new AudioVersion
            {
                AssetId = asset.Id,
                Number = 1 + await db.AudioVersions.Where(v => v.AssetId == asset.Id)
                    .MaxAsync(v => v.Number, cancellationToken),
                Origin = AudioOrigin.Correction,
                FileId = fileId,
                OriginalName = source.OriginalName,
                SizeBytes = new FileInfo(output).Length,
                Format = "flac",
                Sha256 = await AnalyzeAudio.HashAsync(output, cancellationToken),
            };
            version.Apply(measure with { IsClipped = original.IsClipped }, target.Lufs);
            db.AudioVersions.Add(version);

            // Deux temps : la version doit exister avant d'être désignée.
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            asset.Retain(version);
            asset.Status = AudioStatus.Ready;
            await db.SaveChangesAsync(cancellationToken);
            await ads.SoundReadyAsync(asset, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return;
        }

        await using var done = await db.Database.BeginTransactionAsync(cancellationToken);
        asset.Status = AudioStatus.Ready;
        await db.SaveChangesAsync(cancellationToken);
        await ads.SoundReadyAsync(asset, cancellationToken);
        await done.CommitAsync(cancellationToken);
    }
}
