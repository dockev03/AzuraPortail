using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Accounts;

/// <summary>Efface chaque nuit les sessions et les invitations expirées.</summary>
public sealed class PurgeExpiredAccess(PortalDbContext db, TimeProvider timeProvider) : IJobHandler
{
    public const string Type = "accounts.purge";

    public static readonly TimeOnly Time = new(3, 45);

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        await db.Sessions.Where(s => s.ExpiresAt <= now).ExecuteDeleteAsync(cancellationToken);
        await db.Invitations.Where(i => i.ExpiresAt <= now).ExecuteDeleteAsync(cancellationToken);
    }
}
