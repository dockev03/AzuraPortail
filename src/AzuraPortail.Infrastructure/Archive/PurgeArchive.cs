using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Archive;

/// <summary>Efface chaque nuit les fichiers et les trous plus vieux que la durée réglée par la station.</summary>
public sealed class PurgeArchive(PortalDbContext db, ArchiveStorage storage, TimeProvider timeProvider) : IJobHandler
{
    public const string Type = "archive.purge";

    public static readonly TimeOnly Time = new(4, 5);

    /// <summary>Plus long qu'aucun fichier : un fichier commencé avant est entièrement périmé.</summary>
    private static readonly TimeSpan _longest = TimeSpan.FromHours(2);

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        if (await db.Stations.OrderBy(s => s.CreatedAt).FirstOrDefaultAsync(cancellationToken) is not { } station)
        {
            return;
        }

        var limit = timeProvider.GetUtcNow().AddDays(-station.ArchiveRetentionDays);
        var before = limit - _longest;

        // Les fichiers d'abord : interrompue, la purge reprend la nuit suivante.
        foreach (var start in storage.Starts().Where(s => s < before))
        {
            File.Delete(storage.PathOf(start));
        }

        await db.ArchiveHours.Where(h => h.StartedAt < before).ExecuteDeleteAsync(cancellationToken);
        await db.ArchiveGaps.Where(g => g.EndedAt < limit).ExecuteDeleteAsync(cancellationToken);
    }
}
