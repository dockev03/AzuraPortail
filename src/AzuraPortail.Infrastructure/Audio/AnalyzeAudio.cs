using System.Security.Cryptography;
using System.Text.Json;
using AzuraPortail.Core.Audio;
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

/// <summary>Vérifie un son reçu, tire sa forme d'onde et sa pré-écoute, ou le refuse et l'efface.</summary>
public sealed class AnalyzeAudio(PortalDbContext db, AudioStorage storage, AudioProbe probe, AudioSlots slots)
    : IJobHandler
{
    public const string Type = "audio.analyze";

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

        await slots.Semaphore.WaitAsync(cancellationToken);
        try
        {
            var source = storage.OriginalPath(version.FileId);
            var analysis = await probe.AnalyzeAsync(source, storage.PreviewPath(version.FileId), cancellationToken);
            if (analysis.Rejection is null)
            {
                await using var stream = File.OpenRead(source);
                version.Sha256 = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken));
                version.Format = analysis.Format;
                version.DurationMs = analysis.DurationMs;
                version.Peaks = analysis.Peaks;
                asset.Sha256 = version.Sha256;
                asset.DurationMs = analysis.DurationMs;
                asset.Status = AudioStatus.Ready;
            }
            else
            {
                Reject(asset, analysis.Rejection);
            }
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

        await db.SaveChangesAsync(cancellationToken);
        if (asset.Status == AudioStatus.Rejected)
        {
            storage.Delete(version.FileId);
        }
    }

    private static void Reject(AudioAsset asset, string rejection)
    {
        asset.Status = AudioStatus.Rejected;
        asset.Rejection = rejection;
    }
}
