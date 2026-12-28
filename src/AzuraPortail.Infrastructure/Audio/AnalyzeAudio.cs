using System.Security.Cryptography;
using System.Text.Json;
using AzuraPortail.Core.Audio;
using AzuraPortail.Infrastructure.Ads;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Audio;

public sealed record AnalyzeAudioPayload(Guid VersionId);

/// <summary>Au plus deux analyses à la fois (ARCHITECTURE.md).</summary>
public sealed class AudioSlots : IDisposable
{
    public SemaphoreSlim Semaphore { get; } = new(2);

    public void Dispose() => Semaphore.Dispose();
}

/// <summary>
/// Vérifie et mesure un son reçu, tire sa pré-écoute, ou le refuse et l'efface. S'il y a de quoi corriger, il reste
/// « en cours » jusqu'à <see cref="CorrectAudio"/>.
/// </summary>
public sealed class AnalyzeAudio(
    PortalDbContext db, AudioStorage storage, AudioProbe probe, AudioSlots slots, JobQueue queue,
    AdNotifications ads, TimeProvider timeProvider)
    : IJobHandler
{
    public const string Type = "audio.analyze";

    /// <summary>Attente avant de reprendre une prise quand le disque est plein.</summary>
    public static readonly TimeSpan StorageRetry = TimeSpan.FromMinutes(15);

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Deserialize<AnalyzeAudioPayload>(job.Payload, JsonSerializerOptions.Web)!;
        var version = await db.AudioVersions.SingleOrDefaultAsync(v => v.Id == payload.VersionId, cancellationToken);
        var asset = version is null
            ? null
            : await db.AudioAssets.SingleOrDefaultAsync(a => a.Id == version.AssetId, cancellationToken);
        if (version is null || asset is not { Status: AudioStatus.Processing })
        {
            return;
        }

        var target = (await db.Stations.AsNoTracking().SingleAsync(s => s.Id == asset.StationId, cancellationToken))
            .Loudness;
        var correction = default(AudioCorrection);
        await slots.Semaphore.WaitAsync(cancellationToken);
        try
        {
            var source = storage.OriginalPath(version.FileId);
            var analysis = version.Origin == AudioOrigin.Recording
                && !await probe.ConvertTakeAsync(
                    source, storage.Space().Free - AudioRules.ReservedDiskBytes, cancellationToken)
                    ? AudioAnalysis.Refused(AudioRejection.NotAudio)
                    : await probe.AnalyzeAsync(source, storage.PreviewPath(version.FileId), cancellationToken);
            if (analysis.Measure is { } measure)
            {
                await storage.WritePeaksAsync(version.FileId, analysis.FinePeaks!, cancellationToken);
                version.SizeBytes = new FileInfo(source).Length;
                version.Sha256 = await HashAsync(source, cancellationToken);
                version.Format = analysis.Format;
                version.Apply(measure, target.Lufs);
                asset.Retain(version);
                correction = AudioCorrection.For(measure, target);
                asset.Status = correction is null ? AudioStatus.Ready : AudioStatus.Processing;
            }
            else
            {
                Reject(asset, analysis.Rejection!);
            }
        }
        catch (StorageShortageException)
        {
            // Ni refus ni effacement : la prise est le seul exemplaire. Elle attend qu'il y ait de la place.
            await queue.EnqueueAsync(
                Type, payload, asset.StationId, runAt: timeProvider.GetUtcNow() + StorageRetry,
                cancellationToken: cancellationToken);
            return;
        }
        catch (Exception) when (job.Attempts >= job.MaxAttempts && !cancellationToken.IsCancellationRequested)
        {
            // Dernière tentative : le son ne doit pas rester « en cours » pour toujours.
            Reject(asset, AudioRejection.AnalysisFailed);
            await db.SaveChangesAsync(cancellationToken);
            throw;
        }
        finally
        {
            slots.Semaphore.Release();
        }

        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            await db.SaveChangesAsync(cancellationToken);
            await ads.SoundReadyAsync(asset, cancellationToken);
            if (correction is not null)
            {
                await queue.EnqueueAsync(
                    CorrectAudio.Type,
                    new CorrectAudioPayload(version.Id, Guid.CreateVersion7()),
                    asset.StationId,
                    cancellationToken: cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        }

        if (asset.Status == AudioStatus.Rejected)
        {
            storage.Delete(version.FileId);
        }
    }

    internal static async Task<string> HashAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken));
    }

    private static void Reject(AudioAsset asset, string rejection)
    {
        asset.Status = AudioStatus.Rejected;
        asset.Rejection = rejection;
    }
}
