using AzuraPortail.Core;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Plays;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Notifications;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AzuraPortail.Infrastructure.Plays;

/// <summary>
/// Collecte H24 (STU-02) : lit les passages terminés du plugin depuis le dernier curseur. Les passages d'une
/// page et l'avance du curseur sont écrits ensemble, un rejeu ne crée donc ni doublon ni perte.
/// </summary>
public sealed partial class PlayCollector(
    PortalDbContext db,
    IAzuraCastPluginClient plugin,
    NotificationService notifications,
    TimeProvider timeProvider,
    ILogger<PlayCollector> logger) : IJobHandler
{
    public const string Type = "plays.collect";

    public const string Source = "azuracast";

    public const string InvalidCursor = "invalid_cursor";

    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    /// <summary>Source muette depuis plus longtemps : un trou est ouvert.</summary>
    public static readonly TimeSpan GapThreshold = TimeSpan.FromMinutes(5);

    private const int PageSize = AzuraCastPluginClient.MaxPlays;

    public static string EventIdOf(long historyId) => $"{PlayOrigin.H24}:{historyId}";

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        var stationId = await db.Stations.OrderBy(s => s.CreatedAt)
            .Select(s => (Guid?)s.Id).FirstOrDefaultAsync(cancellationToken);
        if (stationId is null)
        {
            return;
        }

        var cursor = await db.PlayCursors
            .SingleOrDefaultAsync(c => c.StationId == stationId && c.Source == Source, cancellationToken);
        if (cursor is null)
        {
            cursor = new PlayCursor { StationId = stationId.Value, Source = Source };
            db.PlayCursors.Add(cursor);
        }

        try
        {
            await CollectAsync(cursor, cancellationToken);
        }
        catch (AzuraCastException exception) when (exception.Code == InvalidCursor)
        {
            await LoseAsync(cursor, cancellationToken);
        }
        catch (AzuraCastException exception)
        {
            // Pas d'échec du travail : le trou est la trace, le passage suivant relance.
            await OpenGapAsync(cursor, cancellationToken);
            LogSourceUnavailable(exception.Code);
        }
    }

    private async Task CollectAsync(PlayCursor cursor, CancellationToken cancellationToken)
    {
        while (true)
        {
            var before = cursor.Cursor;
            var page = await plugin.GetPlaysAsync(before, PageSize, cancellationToken);
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await StoreAsync(cursor, page, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            if (page.Plays.Count < PageSize || page.Cursor == before)
            {
                break;
            }
        }

        // Tout ce que la source avait gardé a été relu : le trou est comblé.
        var now = timeProvider.GetUtcNow();
        await db.PlayGaps
            .Where(g => g.StationId == cursor.StationId && g.Status == PlayGapStatus.Open)
            .ExecuteUpdateAsync(
                set => set.SetProperty(g => g.Status, PlayGapStatus.Filled)
                    .SetProperty(g => g.EndedAt, now)
                    .SetProperty(g => g.UpdatedAt, now),
                cancellationToken);
    }

    private async Task StoreAsync(PlayCursor cursor, PlayPage page, CancellationToken cancellationToken)
    {
        var ids = page.Plays.Select(p => EventIdOf(p.HistoryId)).ToList();
        var known = (await db.Plays
            .Where(p => p.StationId == cursor.StationId && ids.Contains(p.EventId))
            .Select(p => p.EventId)
            .ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
        foreach (var play in page.Plays)
        {
            if (!known.Add(EventIdOf(play.HistoryId)))
            {
                continue;
            }

            db.Plays.Add(new Play
            {
                StationId = cursor.StationId,
                EventId = EventIdOf(play.HistoryId),
                Origin = PlayOrigin.H24,
                StartedAt = play.StartedAt,
                EndedAt = play.EndedAt,
                MediaRef = play.MediaId,
                PlanItemId = play.PlanItemId,
                MediaPosition = play.MediaPosition,
                Listeners = play.Listeners,
                Live = play.Live,
            });
        }

        cursor.Cursor = page.Cursor;
        cursor.LastSuccessAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task OpenGapAsync(PlayCursor cursor, CancellationToken cancellationToken)
    {
        // Jamais joint : rien n'a pu manquer, aucun trou à compter.
        if (cursor.LastSuccessAt is not { } last
            || timeProvider.GetUtcNow() - last < GapThreshold
            || await db.PlayGaps.AnyAsync(
                g => g.StationId == cursor.StationId && g.Status == PlayGapStatus.Open, cancellationToken))
        {
            return;
        }

        db.PlayGaps.Add(new PlayGap { StationId = cursor.StationId, StartedAt = last });
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Curseur refusé : l'historique d'AzuraCast ne le couvre plus. On relit depuis le début.</summary>
    private async Task LoseAsync(PlayCursor cursor, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var gap = await db.PlayGaps.SingleOrDefaultAsync(
            g => g.StationId == cursor.StationId && g.Status == PlayGapStatus.Open, cancellationToken);
        if (gap is null)
        {
            gap = new PlayGap { StationId = cursor.StationId, StartedAt = cursor.LastSuccessAt ?? now };
            db.PlayGaps.Add(gap);
        }

        gap.Status = PlayGapStatus.Lost;
        gap.EndedAt = now;
        cursor.Cursor = null;
        cursor.LastSuccessAt = now; // La source a répondu : elle est joignable.

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        var data = new Dictionary<string, string>
        {
            ["from"] = await db.LocalDateAsync(timeProvider, gap.StartedAt, cancellationToken),
            ["to"] = await db.LocalDateAsync(timeProvider, now, cancellationToken),
        };
        var recipients = await db.Users
            .Where(u => u.StationId == cursor.StationId && u.IsActive
                && u.Grants.Any(g => g.Role == Role.Admin || g.Role == Role.StationManager))
            .ToListAsync(cancellationToken);
        foreach (var user in recipients)
        {
            await notifications.NotifyAsync(user, NotificationType.PlaysLost, data, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        LogGapLost();
    }

    [LoggerMessage(LogLevel.Warning, "Collecte des passages impossible : {Code}.")]
    private partial void LogSourceUnavailable(string code);

    [LoggerMessage(LogLevel.Error, "Passages perdus : le curseur n'est plus couvert par l'historique d'AzuraCast.")]
    private partial void LogGapLost();
}
