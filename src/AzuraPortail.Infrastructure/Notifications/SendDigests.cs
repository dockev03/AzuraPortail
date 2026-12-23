using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Texts;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Notifications;

/// <summary>Chaque matin, à l'heure de la station : un seul e-mail par personne pour ce qui attendait.</summary>
public sealed class SendDigests(PortalDbContext db, NotificationService notifications, TimeProvider timeProvider)
    : IJobHandler
{
    public const string Type = "notifications.digest";

    public static readonly TimeOnly Time = new(7, 0);

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        var waiting = await db.Notifications.AsNoTracking()
            .Where(n => n.MailQueuedAt == null)
            .OrderBy(n => n.CreatedAt).ThenBy(n => n.Id)
            .ToListAsync(cancellationToken);

        foreach (var group in waiting.GroupBy(n => n.UserId))
        {
            // Marquage et mise en file ensemble : un travail rejoué n'envoie rien en double.
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var ids = group.Select(n => n.Id).ToList();
            var now = timeProvider.GetUtcNow();
            var claimed = await db.Notifications
                .Where(n => ids.Contains(n.Id) && n.MailQueuedAt == null)
                .ExecuteUpdateAsync(
                    set => set.SetProperty(n => n.MailQueuedAt, now).SetProperty(n => n.UpdatedAt, now),
                    cancellationToken);
            var user = await db.Users.AsNoTracking()
                .SingleOrDefaultAsync(u => u.Id == group.Key && u.IsActive, cancellationToken);
            var unread = group.Where(n => n.ReadAt is null).Select(notifications.Render).ToList();

            if (claimed == ids.Count && user is not null && unread.Count > 0)
            {
                await notifications.SendAsync(
                    user,
                    ServerTexts.Get("mail.digest.subject"),
                    string.Join("\n\n", unread.Select(content => $"- {content.Title}\n  {content.Text}")),
                    cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        }
    }
}
