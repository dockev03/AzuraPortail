using System.Globalization;
using AzuraPortail.Core.Access;
using AzuraPortail.Infrastructure.Notifications;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Planning;

/// <summary>Qui prévenir pour le planning et le studio.</summary>
public sealed class PlanningNotices(PortalDbContext db, NotificationService notifications)
{
    /// <summary>Les responsables d'antenne de toute la station, à défaut les admins.</summary>
    public async Task<List<Guid>> ManagersAsync(CancellationToken cancellationToken)
    {
        foreach (var role in (Role[])[Role.StationManager, Role.Admin])
        {
            var found = await db.RoleGrants.Where(g => g.Role == role && g.ShowId == null)
                .Join(db.Users.Where(u => u.IsActive), g => g.UserId, u => u.Id, (_, u) => u.Id)
                .Distinct().ToListAsync(cancellationToken);
            if (found.Count > 0)
            {
                return found;
            }
        }

        return [];
    }

    /// <param name="except">La personne qui agit : elle sait déjà.</param>
    public async Task SendAsync(
        string type,
        IReadOnlyDictionary<string, string> data,
        IEnumerable<Guid> recipients,
        Guid? except,
        CancellationToken cancellationToken)
    {
        var ids = recipients.Where(id => id != except).Distinct().ToList();
        var users = await db.Users.Where(u => u.IsActive && ids.Contains(u.Id)).ToListAsync(cancellationToken);
        foreach (var user in users)
        {
            await notifications.NotifyAsync(user, type, data, cancellationToken);
        }
    }

    public static string Day(DateOnly date) => date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    public static string Hour(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);
}
