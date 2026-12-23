using System.Text.Json;
using AzuraPortail.Core.Accounts;
using AzuraPortail.Core.Notifications;
using AzuraPortail.Infrastructure.Mail;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Texts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AzuraPortail.Infrastructure.Notifications;

public sealed record NotificationContent(string Title, string Text);

public sealed class NotificationService(
    PortalDbContext db,
    MailQueue mail,
    IEnumerable<NotificationType> types,
    IOptions<PortalOptions> options,
    TimeProvider timeProvider)
{
    /// <summary>Crée la notification et met son e-mail en file, sauf choix du résumé quotidien.</summary>
    public async Task NotifyAsync(
        AppUser user,
        string type,
        IReadOnlyDictionary<string, string> data,
        CancellationToken cancellationToken)
    {
        var definition = types.Single(t => t.Code == type);
        await using var transaction = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(cancellationToken)
            : null;

        var immediate = definition.AlwaysImmediate || !user.EmailDigest;
        var notification = new Notification
        {
            StationId = user.StationId,
            UserId = user.Id,
            Type = type,
            Data = JsonSerializer.Serialize(data),
            MailQueuedAt = immediate ? timeProvider.GetUtcNow() : null,
        };
        db.Notifications.Add(notification);
        await db.SaveChangesAsync(cancellationToken);
        if (immediate)
        {
            var content = Render(notification);
            await SendAsync(user, content.Title, content.Text, cancellationToken);
        }

        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
    }

    public NotificationContent Render(Notification notification)
    {
        var definition = types.SingleOrDefault(t => t.Code == notification.Type);
        if (definition is null)
        {
            return new(notification.Type, string.Empty); // Genre retiré depuis : la ligne reste lisible.
        }

        var data = JsonSerializer.Deserialize<Dictionary<string, string>>(notification.Data)!;
        return new(NotificationType.Fill(definition.Title, data), NotificationType.Fill(definition.Body, data));
    }

    internal async Task SendAsync(AppUser user, string subject, string text, CancellationToken cancellationToken)
    {
        var station = await db.Stations.Select(s => s.Name).SingleAsync(cancellationToken);
        var body = ServerTexts.Get("mail.notification.body", new Dictionary<string, string>
        {
            ["name"] = user.Name,
            ["content"] = text,
            ["link"] = options.Value.Link("/notifications"),
        });
        await mail.EnqueueAsync(
            user.StationId,
            new OutgoingMail(user.Email, user.Name, station, $"{station} : {subject}", body),
            notAfter: null,
            cancellationToken);
    }
}
