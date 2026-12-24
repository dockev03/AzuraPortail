using AzuraPortail.Core.Playout;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Playout;

/// <summary>Une alerte et ce que la preuve en dit.</summary>
public sealed record StudioAlertState(StudioAlert Alert, bool TooLate);

/// <summary>Alertes de dernière minute (STU-05).</summary>
public sealed class StudioAlerts(PortalDbContext db, TimeProvider timeProvider)
{
    /// <summary>La dernière alerte de chaque élément qui peut encore commencer.</summary>
    public async Task<IReadOnlyList<StudioAlert>> OpenAsync(Guid stationId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var alerts = await db.StudioAlerts.AsNoTracking()
            .Where(a => a.StationId == stationId && a.WindowEnd > now)
            .ToListAsync(cancellationToken);
        return [.. alerts.GroupBy(a => a.PlayoutItemId)
            .Select(group => group.MaxBy(a => a.Revision)!)
            .OrderBy(a => a.DueAt).ThenBy(a => a.Id)];
    }

    /// <summary>Faux : alerte inconnue. Un second « Vu » garde la première heure.</summary>
    public async Task<bool> MarkSeenAsync(Guid stationId, Guid id, CancellationToken cancellationToken)
    {
        var alert = await db.StudioAlerts.SingleOrDefaultAsync(
            a => a.StationId == stationId && a.Id == id, cancellationToken);
        if (alert is null)
        {
            return false;
        }

        alert.SeenAt ??= timeProvider.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// Trop tard : le studio garde l'ancienne version, ou un fichier retiré a tout de même un passage sur cet
    /// élément.
    /// </summary>
    public async Task<IReadOnlyList<StudioAlertState>> JudgeAsync(
        IReadOnlyList<StudioAlert> alerts, CancellationToken cancellationToken)
    {
        var items = alerts.Select(a => (Guid?)a.PlayoutItemId).Distinct().ToList();
        var plays = await db.Plays.AsNoTracking()
            .Where(p => items.Contains(p.PlanItemId))
            .Select(p => new { p.PlanItemId, p.AudioVersionId, p.MediaRef })
            .ToListAsync(cancellationToken);
        return [.. alerts.Select(alert => new StudioAlertState(alert, alert.KeptByStudioAt is not null || plays.Any(p =>
            p.PlanItemId == alert.PlayoutItemId
            && (p.AudioVersionId is { } version
                ? alert.RemovedVersionIds.Contains(version)
                : p.MediaRef is not null && alert.RemovedMediaRefs.Contains(p.MediaRef)))))];
    }

    /// <summary>Rattache à la chronique les alertes de son élément, qui n'en sait rien.</summary>
    public Task LinkSegmentAsync(Guid itemId, Guid segmentId, CancellationToken cancellationToken) =>
        db.StudioAlerts.Where(a => a.PlayoutItemId == itemId && a.SegmentId == null)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.SegmentId, segmentId), cancellationToken);
}
