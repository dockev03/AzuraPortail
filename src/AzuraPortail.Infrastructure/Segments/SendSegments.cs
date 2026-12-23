using System.Globalization;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Segments;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AzuraPortail.Infrastructure.Segments;

/// <summary>
/// Envoie à AzuraCast la version validée de chaque chronique, puis la publie dans le plan. Un échec ne perd
/// rien : le passage suivant recommence tant que la fenêtre est ouverte.
/// </summary>
public sealed partial class SendSegments(
    PortalDbContext db,
    AudioStorage storage,
    IAzuraCastClient azuraCast,
    PlayoutPlan plan,
    TimeProvider timeProvider,
    ILogger<SendSegments> logger) : IJobHandler
{
    public const string Type = "segment.send";

    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        if (await db.FirstStationIdAsync(cancellationToken) is not { } stationId)
        {
            return;
        }

        var now = timeProvider.GetUtcNow();
        var due = await db.Segments
            .Where(s => s.StationId == stationId && s.Status == SegmentStatus.Approved && s.WindowEnd > now)
            .OrderBy(s => s.DueAt)
            .Select(s => s.Id)
            .ToListAsync(cancellationToken);
        foreach (var id in due)
        {
            db.ChangeTracker.Clear();
            try
            {
                await SendAsync(stationId, id, cancellationToken);
            }
            catch (AzuraCastException exception)
            {
                LogNotSent(id, exception.Code);
            }
            catch (PlayoutException exception)
            {
                LogNotSent(id, exception.Code);
                if (exception.Code == PlayoutErrors.AlreadyStarted)
                {
                    await KeepSentAsync(stationId, id, cancellationToken);
                }
            }
        }
    }

    private async Task SendAsync(Guid stationId, Guid id, CancellationToken cancellationToken)
    {
        var segment = await db.Segments.AsNoTracking().SingleAsync(s => s.Id == id, cancellationToken);
        var version = await db.AudioVersions.SingleAsync(v => v.Id == segment.ApprovedVersionId, cancellationToken);
        var sound = await db.AudioAssets.AsNoTracking()
            .SingleAsync(a => a.Id == version.AssetId, cancellationToken);
        var show = await db.Shows.IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(s => s.Id == segment.ShowId, cancellationToken);
        var title = await MediaTitleAsync(stationId, sound, cancellationToken);

        // Hors du verrou : l'envoi d'un gros fichier ne doit bloquer ni le plan ni les écrans.
        if (version.AzuracastMediaId is null)
        {
            await using var file = File.OpenRead(storage.SourcePath(version));
            var media = await azuraCast.UploadAsync(
                PortalPaths.Root, $"{version.Id:N}.{Extension(version)}", file, cancellationToken);

            // Un titre propre à chaque son : deux titres identiques de suite ne seraient pas prouvés.
            await azuraCast.SetTagsAsync(media.Id, title, show.Name, cancellationToken);
            version.AzuracastMediaId = media.UniqueId;
            await db.SaveChangesAsync(cancellationToken);
        }

        await using var scope = await PlayoutLock.TakeAsync(db, stationId, cancellationToken);
        var current = await db.Segments.SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (current is not { Status: SegmentStatus.Approved } || current.ApprovedVersionId != version.Id
            || current.DueAt != segment.DueAt || current.WindowEnd <= timeProvider.GetUtcNow())
        {
            return; // Changée pendant l'envoi : le passage suivant la reprendra.
        }

        var request = new PlayoutRequest(
            PlayoutSource.Segment,
            $"{show.Name} : {current.Title}",
            current.DueAt,
            current.WindowEnd,
            current.Mode,
            [new(version.AzuracastMediaId, title, show.Name,
                TimeSpan.FromMilliseconds(version.DurationMs!.Value), version.Id)]);
        var published = current.PlayoutItemId is { } itemId
            ? await plan.ReplaceAsync(stationId, itemId, request, cancellationToken)
            : await plan.PublishAsync(stationId, request, cancellationToken);
        current.PlayoutItemId = published.Item.Id;
        current.Status = SegmentStatus.Scheduled;
        await scope.CommitAsync(cancellationToken);
    }

    /// <summary>Trop tard pour remplacer : ce qui est déjà au plan reste, et la chronique le dit.</summary>
    private async Task KeepSentAsync(Guid stationId, Guid id, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        await using var scope = await PlayoutLock.TakeAsync(db, stationId, cancellationToken);
        var segment = await db.Segments.SingleAsync(s => s.Id == id, cancellationToken);
        if (segment is not { Status: SegmentStatus.Approved, PlayoutItemId: { } itemId })
        {
            return;
        }

        segment.ApprovedVersionId = await db.PlayoutItemMedia.Where(m => m.ItemId == itemId)
            .Select(m => m.AudioVersionId).FirstAsync(cancellationToken);
        segment.AudioAssetId = await db.AudioVersions.Where(v => v.Id == segment.ApprovedVersionId)
            .Select(v => v.AssetId).SingleAsync(cancellationToken);
        segment.Status = SegmentStatus.Scheduled;
        await scope.CommitAsync(cancellationToken);
    }

    private async Task<string> MediaTitleAsync(
        Guid stationId, AudioAsset sound, CancellationToken cancellationToken)
    {
        var timeZone = await db.Stations.Where(s => s.Id == stationId).Select(s => s.TimeZone)
            .SingleAsync(cancellationToken);
        var local = StationClock.TryCreate(timeZone, timeProvider)!.ToLocal(sound.CreatedAt);
        return string.Create(CultureInfo.InvariantCulture, $"{sound.Title} ({local:dd/MM HH:mm})");
    }

    private static string Extension(AudioVersion version) => version.Format switch
    {
        "mp3" or "wav" or "flac" or "aac" or "ogg" => version.Format,
        _ => throw new InvalidOperationException($"Format de son inattendu : {version.Format}."),
    };

    [LoggerMessage(LogLevel.Warning, "Chronique {Id} non envoyée : {Code}. Nouvel essai au passage suivant.")]
    private partial void LogNotSent(Guid id, string code);
}
