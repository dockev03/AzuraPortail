using System.Text.Json;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Music;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Music;

public enum LibrarySoundStatus
{
    Preparing,
    Ready,

    /// <summary>Format non lu, fichier trop gros ou préparation en échec : les points se saisissent en chiffres.</summary>
    Unreadable,
}

/// <param name="Lufs">Volume du titre entier. Nul s'il est illisible ou muet.</param>
public sealed record LibrarySoundState(LibrarySoundStatus Status, double? Lufs = null);

public sealed record LibrarySoundPayload(Guid TrackId, int LengthMs);

/// <summary>
/// Pré-écoute et forme d'onde d'un titre d'AzuraCast (MUS-06). Préparées à la demande par le worker, gardées
/// quelques jours : l'original reste dans AzuraCast.
/// </summary>
public sealed class LibrarySounds(PortalDbContext db, AudioStorage storage, JobQueue queue, TimeProvider timeProvider)
{
    /// <summary>Une préparation en échec n'est pas retentée à chaque ouverture de la fiche.</summary>
    private static readonly TimeSpan _retryAfter = TimeSpan.FromMinutes(5);

    public string PreviewPath(Track track) => storage.LibraryPath(track.Id, track.LengthMs, ".mp3");

    public string PeaksPath(Track track) => storage.LibraryPath(track.Id, track.LengthMs, ".peaks");

    /// <summary>État du son ; demande sa préparation au worker s'il manque.</summary>
    public async Task<LibrarySoundState> PrepareAsync(Track track, CancellationToken cancellationToken)
    {
        if (await ReadAsync(storage, track.Id, track.LengthMs, cancellationToken) is { } state)
        {
            return state;
        }

        var prefix = FormattableString.Invariant($"{PrepareLibrarySound.Type}:{track.Id}:{track.LengthMs}:");
        var last = await db.Jobs.AsNoTracking()
            .Where(j => j.Type == PrepareLibrarySound.Type && j.DedupKey!.StartsWith(prefix))
            .OrderByDescending(j => j.CreatedAt)
            .Select(j => new { j.Status, j.FinishedAt })
            .FirstOrDefaultAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        if (last?.Status is JobStatus.Pending or JobStatus.Running)
        {
            return new(LibrarySoundStatus.Preparing);
        }

        if (last?.Status == JobStatus.Failed && last.FinishedAt > now - _retryAfter)
        {
            return new(LibrarySoundStatus.Unreadable);
        }

        await queue.EnqueueAsync(
            PrepareLibrarySound.Type,
            new LibrarySoundPayload(track.Id, track.LengthMs),
            track.StationId,
            dedupKey: FormattableString.Invariant($"{prefix}{now.ToUnixTimeSeconds()}"),
            maxAttempts: PrepareLibrarySound.Attempts,
            cancellationToken: cancellationToken);
        return new(LibrarySoundStatus.Preparing);
    }

    /// <summary>Nul : pas encore préparé.</summary>
    internal static async Task<LibrarySoundState?> ReadAsync(
        AudioStorage storage, Guid trackId, int lengthMs, CancellationToken cancellationToken)
    {
        try
        {
            var json = await File.ReadAllBytesAsync(
                storage.LibraryPath(trackId, lengthMs, ".json"), cancellationToken);
            return JsonSerializer.Deserialize<LibrarySoundState>(json, JsonSerializerOptions.Web);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }
}

/// <summary>Copie le titre depuis AzuraCast, le mesure, puis efface la copie.</summary>
public sealed class PrepareLibrarySound(
    PortalDbContext db, IAzuraCastClient azuraCast, AudioStorage storage, AudioProbe probe, AudioSlots slots)
    : IJobHandler
{
    public const string Type = "library.sound";

    /// <summary>Quelqu'un attend devant l'écran.</summary>
    public const int Attempts = 2;

    private static readonly TimeSpan _downloadTimeout = TimeSpan.FromMinutes(10);

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        var (trackId, lengthMs) = job.ReadPayload<LibrarySoundPayload>();
        var track = await db.Tracks.AsNoTracking().SingleOrDefaultAsync(t => t.Id == trackId, cancellationToken);
        if (track is not { RetiredAt: null, MissingSince: null } || track.LengthMs != lengthMs
            || await LibrarySounds.ReadAsync(storage, trackId, lengthMs, cancellationToken) is not null)
        {
            return;
        }

        if (storage.Space().Free - AudioRules.MaxSizeBytes < AudioRules.ReservedDiskBytes)
        {
            throw new InvalidOperationException("Disque presque plein : titre non préparé.");
        }

        var source = storage.LibraryPath(trackId, lengthMs, ".source");
        await slots.Semaphore.WaitAsync(cancellationToken);
        try
        {
            var analysis = await DownloadAsync(track.AzuraCastId, source, cancellationToken)
                ? await probe.AnalyzeAsync(source, storage.LibraryPath(trackId, lengthMs, ".mp3"), cancellationToken)
                : AudioAnalysis.Refused(AudioRejection.TooLong);
            if (analysis.Measure is not null)
            {
                await AudioStorage.WriteAsync(
                    storage.LibraryPath(trackId, lengthMs, ".peaks"), analysis.FinePeaks!, cancellationToken);
            }

            // Écrit en dernier : sa présence dit que le reste est là.
            var state = analysis.Measure is { } measure
                ? new LibrarySoundState(LibrarySoundStatus.Ready, measure.Lufs)
                : new LibrarySoundState(LibrarySoundStatus.Unreadable);
            await AudioStorage.WriteAsync(
                storage.LibraryPath(trackId, lengthMs, ".json"),
                JsonSerializer.SerializeToUtf8Bytes(state, JsonSerializerOptions.Web),
                cancellationToken);
        }
        finally
        {
            File.Delete(source);
            slots.Semaphore.Release();
        }
    }

    private async Task<bool> DownloadAsync(int azuraCastId, string path, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(_downloadTimeout);
        await using var file = File.Create(path);
        return await azuraCast.DownloadAsync(azuraCastId, file, AudioRules.MaxSizeBytes, limit.Token);
    }
}
