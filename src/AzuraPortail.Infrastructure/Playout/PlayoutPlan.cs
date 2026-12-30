using AzuraPortail.Core.Playout;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Playout;

/// <summary>Élément publié, et ceux de même rang qui le chevauchent : à signaler, jamais bloquant.</summary>
public sealed record PublishedItem(PlayoutItem Item, IReadOnlyList<PlayoutItem> Conflicts);

/// <summary>
/// Entrée unique des modules dans le plan de diffusion (ADR-6). S'inscrit dans la transaction de l'appelant
/// s'il y en a une. Les refus lèvent <see cref="PlayoutException"/>.
/// </summary>
public sealed class PlayoutPlan(
    PortalDbContext db,
    IAzuraCastPluginClient plugin,
    JobQueue queue,
    TimeProvider timeProvider)
{
    /// <summary>Durée du plan envoyé au plugin.</summary>
    public static readonly TimeSpan Horizon = TimeSpan.FromHours(48);

    public async Task<PublishedItem> PublishAsync(
        Guid stationId,
        PlayoutRequest request,
        CancellationToken cancellationToken)
    {
        Check(request);
        await using var scope = await PlayoutLock.TakeAsync(db, stationId, cancellationToken);
        var item = NewItem(stationId, request);
        db.PlayoutItems.Add(item);
        await AlertAsync(scope, item, StudioAlertChange.Added, item.DueAt, item.WindowEnd, [], cancellationToken);
        return await SaveAsync(scope, item, cancellationToken);
    }

    /// <summary>Remplace le contenu et l'heure d'un élément qui n'a pas commencé.</summary>
    public async Task<PublishedItem> ReplaceAsync(
        Guid stationId,
        Guid id,
        PlayoutRequest request,
        CancellationToken cancellationToken)
    {
        Check(request);
        await using var scope = await PlayoutLock.TakeAsync(db, stationId, cancellationToken);
        var item = await WithdrawAsync(stationId, id, cancellationToken);
        List<PlayoutItemMedia> removed = [.. item.Media];
        var (dueAt, windowEnd) = (item.DueAt, item.WindowEnd);
        db.PlayoutItemMedia.RemoveRange(item.Media);
        item.Media.Clear();
        await db.SaveChangesAsync(cancellationToken); // Les positions sont uniques : l'ancien contenu part d'abord.
        Fill(item, request);
        db.PlayoutItemMedia.AddRange(item.Media); // Clés déjà remplies : EF les prendrait pour des lignes existantes.
        item.Status = PlayoutStatus.Planned;
        item.Revision = null;
        item.Issue = null;
        if (item.DueAt >= timeProvider.GetUtcNow() + StudioHandover.Ahead)
        {
            item.StudioHeldAt = null; // Reculé au-delà de ce qui est confié.
        }

        // Avancé ou reculé : l'ancienne heure compte autant que la nouvelle.
        var urgent = StudioAlert.IsLastMinute(dueAt, windowEnd, timeProvider.GetUtcNow());
        await AlertAsync(
            scope, item, StudioAlertChange.Replaced, urgent ? dueAt : item.DueAt, urgent ? windowEnd : item.WindowEnd,
            removed, cancellationToken);
        return await SaveAsync(scope, item, cancellationToken);
    }

    /// <summary>Annule un élément qui n'a pas commencé.</summary>
    public async Task CancelAsync(Guid stationId, Guid id, CancellationToken cancellationToken)
    {
        await using var scope = await PlayoutLock.TakeAsync(db, stationId, cancellationToken);
        var item = await WithdrawAsync(stationId, id, cancellationToken);
        item.Status = PlayoutStatus.Cancelled;
        item.SettledAt = timeProvider.GetUtcNow();
        await AlertAsync(
            scope, item, StudioAlertChange.Withdrawn, item.DueAt, item.WindowEnd, [.. item.Media], cancellationToken);
        await scope.CommitChangedAsync(queue, cancellationToken);
    }

    /// <summary>
    /// Signale au studio un changement de dernière minute (STU-05). Les fichiers retirés s'ajoutent à ceux des
    /// alertes précédentes du même élément.
    /// </summary>
    private async Task AlertAsync(
        PlayoutLock scope,
        PlayoutItem item,
        string change,
        DateTimeOffset dueAt,
        DateTimeOffset windowEnd,
        List<PlayoutItemMedia> removed,
        CancellationToken cancellationToken)
    {
        if (item.Source is PlayoutSource.VoiceTrack or PlayoutSource.Show || !StudioAlert.IsLastMinute(dueAt, windowEnd, timeProvider.GetUtcNow()))
        {
            return;
        }

        var previous = await db.StudioAlerts.AsNoTracking()
            .Where(a => a.PlayoutItemId == item.Id)
            .OrderByDescending(a => a.Revision)
            .FirstOrDefaultAsync(cancellationToken);
        var kept = change == StudioAlertChange.Withdrawn ? [] : item.Media;
        db.StudioAlerts.Add(new StudioAlert
        {
            StationId = item.StationId,
            PlayoutItemId = item.Id,
            SegmentId = previous?.SegmentId,
            Change = change,
            Label = item.Label,
            DueAt = dueAt,
            WindowEnd = windowEnd,
            Revision = scope.State.Revision + 1, // Celle que l'enregistrement va prendre.
            RemovedVersionIds = [.. removed.Where(m => m.AudioVersionId is not null).Select(m => m.AudioVersionId!.Value)
                .Concat(previous?.RemovedVersionIds ?? [])
                .Except(kept.Where(m => m.AudioVersionId is not null).Select(m => m.AudioVersionId!.Value))],
            RemovedMediaRefs = [.. removed.Select(m => m.MediaRef)
                .Concat(previous?.RemovedMediaRefs ?? [])
                .Except(kept.Select(m => m.MediaRef))],
        });
    }

    private void Check(PlayoutRequest request)
    {
        if (PlayoutRules.Check(request, timeProvider.GetUtcNow()) is { } code)
        {
            throw new PlayoutException(code);
        }
    }

    /// <summary>
    /// Élément prêt à enregistrer. Les horloges en écrivent des centaines d'un coup, sous le verrou du plan : elles
    /// passent par ici, sans alerte au studio, qui ne reçoit pas la musique.
    /// </summary>
    internal static PlayoutItem NewItem(Guid stationId, PlayoutRequest request)
    {
        var item = new PlayoutItem
        {
            StationId = stationId,
            Source = request.Source,
            Label = request.Label,
            DueAt = request.DueAt,
            WindowEnd = request.WindowEnd,
            Mode = request.Mode,
            Priority = 0,
        };
        Fill(item, request);
        return item;
    }

    private static void Fill(PlayoutItem item, PlayoutRequest request)
    {
        item.Source = request.Source;
        item.VoiceTrackId = request.VoiceTrackId;
        item.PreparedShowId = request.PreparedShowId;
        item.RecordingId = request.RecordingId;
        item.Airing = request.Airing;
        item.Label = Cut(request.Label, PlayoutRules.MaxLabelLength);
        item.DueAt = WholeSecond(request.DueAt);
        item.WindowEnd = WholeSecond(request.WindowEnd);
        item.Mode = request.Mode;
        item.Priority = PlayoutRules.PriorityOf(request.Source, request.Mode)!.Value;
        item.Media.AddRange(request.Media.Select((sound, position) => new PlayoutItemMedia
        {
            ItemId = item.Id,
            Position = position,
            MediaRef = sound.MediaRef,
            Title = Cut(sound.Title, PlayoutRules.MaxTitleLength),
            Artist = sound.Artist is null ? null : Cut(sound.Artist, PlayoutRules.MaxTitleLength),
            DurationMs = (int)sound.Duration.TotalMilliseconds,
            AudioVersionId = sound.AudioVersionId,
            PreparedItemId = sound.PreparedItemId,
            RecordingPartId = sound.RecordingPartId,
            Mix = sound.Mix,
        }));
    }

    private async Task<PublishedItem> SaveAsync(
        PlayoutLock scope,
        PlayoutItem item,
        CancellationToken cancellationToken)
    {
        // Un élément peut commencer avant et déborder : une journée de marge couvre la durée maximale utile.
        var candidates = await db.PlayoutItems.AsNoTracking().Include(i => i.Media)
            .Where(i => i.StationId == item.StationId && i.Id != item.Id && i.Priority == item.Priority
                && (i.Status == PlayoutStatus.Planned || i.Status == PlayoutStatus.Synced)
                && i.DueAt > item.DueAt.AddDays(-1) && i.DueAt < item.DueAt + item.Duration)
            .OrderBy(i => i.DueAt)
            .ToListAsync(cancellationToken);
        await scope.CommitChangedAsync(queue, cancellationToken);
        return new PublishedItem(item, [.. candidates.Where(other => PlayoutRules.InConflict(item, other))]);
    }

    /// <summary>
    /// Retire l'élément du plugin, seul à savoir s'il a commencé. Injoignable : refus, sinon l'élément pourrait
    /// passer malgré tout.
    /// </summary>
    private async Task<PlayoutItem> WithdrawAsync(Guid stationId, Guid id, CancellationToken cancellationToken)
    {
        var item = await db.PlayoutItems.Include(i => i.Media)
            .SingleOrDefaultAsync(i => i.StationId == stationId && i.Id == id, cancellationToken)
            ?? throw new PlayoutException(PlayoutErrors.NotFound);
        if (item.StudioStartedAt is not null || item.Status is not (PlayoutStatus.Planned or PlayoutStatus.Synced))
        {
            throw new PlayoutException(PlayoutErrors.AlreadyStarted);
        }

        if (item.StudioHeldAt is not null)
        {
            await EnsureStudioFollowsAsync(item, cancellationToken);
            return item; // Déjà retiré du plugin.
        }

        // Jamais envoyé : rien à retirer. « planned » ne suffit pas, un envoi sans réponse a pu être reçu.
        if (item.Status == PlayoutStatus.Planned && item.DueAt > timeProvider.GetUtcNow() + Horizon)
        {
            return item;
        }

        try
        {
            await plugin.DeleteItemAsync(id, cancellationToken);
        }
        catch (AzuraCastException exception)
        {
            switch (exception.Code)
            {
                case AzuraCastErrors.NotFound or PluginNotFound or AzuraCastErrors.NotConfigured:
                    break;
                case AzuraCastErrors.ItemStarted:
                    throw new PlayoutException(PlayoutErrors.AlreadyStarted, exception);
                default:
                    throw new PlayoutException(PlayoutErrors.Unreachable, exception);
            }
        }

        return item;
    }

    /// <summary>
    /// Écran confié au studio : modifiable seulement si le studio reçoit le changement avant l'heure. Sinon il peut
    /// jouer l'ancien contenu, que sa preuve doit retrouver.
    /// </summary>
    private async Task EnsureStudioFollowsAsync(PlayoutItem item, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        if (now >= item.DueAt - StudioHandover.Notice)
        {
            throw new PlayoutException(PlayoutErrors.AlreadyStarted);
        }

        if (!await StudioHandover.HearsAsync(db, item.StationId, now, cancellationToken))
        {
            throw new PlayoutException(PlayoutErrors.StudioSilent);
        }
    }

    /// <summary>Code du plugin pour un élément inconnu, distinct du 404 d'AzuraCast.</summary>
    private const string PluginNotFound = "not_found";

    /// <summary>Le plugin n'a pas cet élément, ou il n'y a pas de plugin : rien à retirer.</summary>
    internal static bool IsAbsent(AzuraCastException exception) =>
        exception.Code is AzuraCastErrors.NotFound or PluginNotFound or AzuraCastErrors.NotConfigured;

    private static DateTimeOffset WholeSecond(DateTimeOffset instant) =>
        new(instant.UtcTicks - (instant.UtcTicks % TimeSpan.TicksPerSecond), TimeSpan.Zero);

    private static string Cut(string text, int length) => text.Length <= length ? text : text[..length];
}
