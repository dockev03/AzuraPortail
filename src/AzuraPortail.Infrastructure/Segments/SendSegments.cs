using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Segments;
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
    PlayoutSounds sounds,
    PlayoutPlan plan,
    StudioAlerts alerts,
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
            catch (IOException exception)
            {
                LogNoFile(exception, id);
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
        // Hors du verrou : l'envoi d'un gros fichier ne doit bloquer ni le plan ni les écrans.
        var media = await sounds.SendAsync(version, sound, show.Name, cancellationToken);

        await using var scope = await PlayoutLock.TakeAsync(db, stationId, cancellationToken);
        var current = await db.Segments.SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (current is not { Status: SegmentStatus.Approved } || current.ApprovedVersionId != version.Id
            || current.DueAt != segment.DueAt)
        {
            return; // Changée pendant l'envoi : le passage suivant la reprendra.
        }

        // L'expiration a pu changer pendant l'envoi. Passé elle, le son ne part plus (CHR-04).
        var expiresAt = await db.AudioAssets.Where(a => a.Id == sound.Id).Select(a => a.ExpiresAt)
            .SingleAsync(cancellationToken);
        var lastStart = SegmentRules.LastStart(current.WindowEnd, expiresAt);
        if (lastStart <= timeProvider.GetUtcNow()
            || SegmentRules.IsExpiredFor(current.DueAt, current.Mode, expiresAt))
        {
            return;
        }

        var request = new PlayoutRequest(
            PlayoutSource.Segment,
            $"{show.Name} : {current.Title}",
            current.DueAt,
            lastStart,
            current.Mode,
            [media]);

        // Le secours mis au plan devient la chronique : un seul élément, jamais les deux à l'antenne.
        var occurrence = current.PlayoutItemId is null
            ? await db.SlotOccurrences.FirstOrDefaultAsync(
                o => o.DueAt == current.DueAt && o.FallbackItemId != null
                    && db.SegmentSlots.IgnoreQueryFilters().Any(s => s.Id == o.SlotId && s.ShowId == current.ShowId),
                cancellationToken)
            : null;
        var published = (current.PlayoutItemId ?? occurrence?.FallbackItemId) is { } itemId
            ? await plan.ReplaceAsync(stationId, itemId, request, cancellationToken)
            : await plan.PublishAsync(stationId, request, cancellationToken);
        if (occurrence is not null)
        {
            occurrence.FallbackItemId = null;
        }

        await alerts.LinkSegmentAsync(published.Item.Id, current.Id, cancellationToken);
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

    [LoggerMessage(LogLevel.Warning, "Chronique {Id} non envoyée : {Code}. Nouvel essai au passage suivant.")]
    private partial void LogNotSent(Guid id, string code);

    [LoggerMessage(LogLevel.Error, "Chronique {Id} non envoyée : fichier illisible ou modifié.")]
    private partial void LogNoFile(Exception exception, Guid id);
}
