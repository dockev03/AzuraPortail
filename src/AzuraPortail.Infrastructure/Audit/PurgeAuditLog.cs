using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Audit;

/// <summary>Efface chaque nuit les entrées de plus de 12 mois (SECURITY.md, données personnelles).</summary>
public sealed class PurgeAuditLog(PortalDbContext db, TimeProvider timeProvider) : IJobHandler
{
    public const string Type = "audit.purge";

    public const int RetentionMonths = 12;

    public static readonly TimeOnly Time = new(3, 50);

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        // Un jour de marge : la base refuse d'effacer plus récent, à sa propre heure.
        var before = timeProvider.GetUtcNow().AddMonths(-RetentionMonths).AddDays(-1);
        await db.AuditEntries.Where(e => e.At < before).ExecuteDeleteAsync(cancellationToken);
    }
}
