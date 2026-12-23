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
        db.PlayoutItems.Add(item);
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
        db.PlayoutItemMedia.RemoveRange(item.Media);
        item.Media.Clear();
        await db.SaveChangesAsync(cancellationToken); // Les positions sont uniques : l'ancien contenu part d'abord.
        Fill(item, request);
        db.PlayoutItemMedia.AddRange(item.Media); // Clés déjà remplies : EF les prendrait pour des lignes existantes.
        item.Status = PlayoutStatus.Planned;
        item.Revision = null;
        item.Issue = null;
        return await SaveAsync(scope, item, cancellationToken);
    }

    /// <summary>Annule un élément qui n'a pas commencé.</summary>
    public async Task CancelAsync(Guid stationId, Guid id, CancellationToken cancellationToken)
    {
        await using var scope = await PlayoutLock.TakeAsync(db, stationId, cancellationToken);
        var item = await WithdrawAsync(stationId, id, cancellationToken);
        item.Status = PlayoutStatus.Cancelled;
        item.SettledAt = timeProvider.GetUtcNow();
        await scope.CommitChangedAsync(queue, cancellationToken);
    }

    private void Check(PlayoutRequest request)
    {
        if (PlayoutRules.Check(request, timeProvider.GetUtcNow()) is { } code)
        {
            throw new PlayoutException(code);
        }
    }

    private static void Fill(PlayoutItem item, PlayoutRequest request)
    {
        item.Source = request.Source;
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

    /// <summary>Code du plugin pour un élément inconnu, distinct du 404 d'AzuraCast.</summary>
    private const string PluginNotFound = "not_found";

    private static DateTimeOffset WholeSecond(DateTimeOffset instant) =>
        new(instant.UtcTicks - (instant.UtcTicks % TimeSpan.TicksPerSecond), TimeSpan.Zero);

    private static string Cut(string text, int length) => text.Length <= length ? text : text[..length];
}
