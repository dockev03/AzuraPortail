using AzuraPortail.Core.Montage;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Notifications;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Montage;

/// <summary>
/// Signale une échéance dépassée, une seule fois, au monteur et à la personne qui a demandé. Rien n'est bloqué. Sert
/// aussi à libérer un rendu resté « en préparation » après la disparition du worker.
/// </summary>
public sealed class MontageWatcher(PortalDbContext db, NotificationService notifications, TimeProvider timeProvider)
    : IJobHandler
{
    public const string Type = "montage.watch";

    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var late = await db.MontageTasks.AsNoTracking()
            .Where(t => t.OverdueAlertedAt == null && t.DueAt <= now
                && (t.Status == MontageStatus.Open || t.Status == MontageStatus.Assigned
                    || t.Status == MontageStatus.Returned))
            .ToListAsync(cancellationToken);
        foreach (var task in late)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            if (await db.MontageTasks.Where(t => t.Id == task.Id && t.OverdueAlertedAt == null)
                .ExecuteUpdateAsync(
                    set => set.SetProperty(t => t.OverdueAlertedAt, now).SetProperty(t => t.UpdatedAt, now),
                    cancellationToken) == 0)
            {
                continue;
            }

            var title = await db.AudioAssets.IgnoreQueryFilters().Where(a => a.Id == task.AssetId)
                .Select(a => a.Title).SingleAsync(cancellationToken);
            var data = await MontageNotice.DataAsync(db, timeProvider, task, title, cancellationToken);
            var recipients = await db.Users
                .Where(u => u.IsActive && (u.Id == task.RequestedById || u.Id == task.EditorId))
                .ToListAsync(cancellationToken);
            foreach (var user in recipients)
            {
                await notifications.NotifyAsync(user, NotificationType.MontageOverdue, data, cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        }

        if (!await db.Jobs.AnyAsync(
            j => j.Type == MontageRender.Type && (j.Status == JobStatus.Pending || j.Status == JobStatus.Running),
            cancellationToken))
        {
            await db.MontageTasks.Where(t => t.RenderStatus == MontageRenderStatus.Processing)
                .ExecuteUpdateAsync(
                    set => set.SetProperty(t => t.RenderStatus, MontageRenderStatus.Failed)
                        .SetProperty(t => t.RenderFileId, (Guid?)null),
                    cancellationToken);
        }
    }
}
