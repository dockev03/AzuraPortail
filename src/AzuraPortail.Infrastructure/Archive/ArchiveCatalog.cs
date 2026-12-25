using AzuraPortail.Core.Access;
using AzuraPortail.Core.Archive;
using AzuraPortail.Infrastructure.Notifications;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Texts;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Archive;

/// <summary>
/// Inscrit en base ce que l'enregistreur a écrit. Les fichiers font foi : après une panne de la base, elle est
/// recalée d'après eux.
/// </summary>
public sealed class ArchiveCatalog(
    PortalDbContext db,
    ArchiveStorage storage,
    NotificationService notifications,
    TimeProvider timeProvider)
{
    /// <summary>Les responsables sont prévenus quand un trou dure depuis plus longtemps.</summary>
    public static readonly TimeSpan AlertAfter = TimeSpan.FromMinutes(5);

    /// <summary>Faux : la station n'existe pas encore, rien n'a été inscrit.</summary>
    public async Task<bool> SaveAsync(ArchiveChanges changes, CancellationToken cancellationToken)
    {
        if (await StationAsync(cancellationToken) is not { } stationId)
        {
            return false;
        }

        var fileIds = changes.Files.Select(f => f.Id).ToList();
        var files = await db.ArchiveHours.Where(h => fileIds.Contains(h.Id))
            .ToDictionaryAsync(h => h.Id, cancellationToken);
        foreach (var file in changes.Files)
        {
            if (!files.TryGetValue(file.Id, out var row))
            {
                row = new() { Id = file.Id, StationId = stationId, StartedAt = file.Start, DurationMs = 0 };
                db.ArchiveHours.Add(row);
            }

            row.DurationMs = (long)file.Duration.TotalMilliseconds;
            row.Sha256 = file.Sha256;
        }

        var gapIds = changes.Gaps.Select(g => g.Id).ToList();
        var gaps = await db.ArchiveGaps.Where(g => gapIds.Contains(g.Id))
            .ToDictionaryAsync(g => g.Id, cancellationToken);
        foreach (var gap in changes.Gaps)
        {
            gaps.TryGetValue(gap.Id, out var row);
            if (gap.End == gap.Start)
            {
                if (row is not null)
                {
                    db.ArchiveGaps.Remove(row);
                }

                continue;
            }

            if (row is null)
            {
                row = new() { Id = gap.Id, StationId = stationId, StartedAt = gap.Start, Cause = gap.Cause };
                db.ArchiveGaps.Add(row);
            }

            row.EndedAt = gap.End;
            row.Cause = gap.Cause;
        }

        await db.SaveChangesAsync(cancellationToken);
        await AlertAsync(stationId, cancellationToken);
        return true;
    }

    /// <summary>
    /// Au démarrage de l'enregistreur : mesure les fichiers absents de la base ou restés ouverts, puis ferme les
    /// trous laissés en cours. <paramref name="existing"/> : fichiers présents avant que l'enregistreur n'écrive.
    /// </summary>
    public async Task<bool> ReconcileAsync(
        IReadOnlyList<DateTimeOffset> existing, CancellationToken cancellationToken)
    {
        if (await StationAsync(cancellationToken) is not { } stationId)
        {
            return false;
        }

        var rows = await db.ArchiveHours.ToDictionaryAsync(h => h.StartedAt, cancellationToken);
        var added = new List<ArchiveHour>();
        foreach (var start in existing)
        {
            var row = rows.GetValueOrDefault(start);
            if (row is { Sha256: not null } || !File.Exists(storage.PathOf(start)))
            {
                continue;
            }

            var (duration, sha256) = await ArchiveFile.MeasureAsync(storage.PathOf(start), cancellationToken);
            if (row is null)
            {
                row = new() { StationId = stationId, StartedAt = start, DurationMs = 0 };
                db.ArchiveHours.Add(row);
                added.Add(row);
                rows[start] = row;
            }

            row.DurationMs = (long)duration.TotalMilliseconds;
            row.Sha256 = sha256;
        }

        await CloseGapsAsync(stationId, rows.Values, added, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task CloseGapsAsync(
        Guid stationId,
        IEnumerable<ArchiveHour> hours,
        List<ArchiveHour> added,
        CancellationToken cancellationToken)
    {
        var ordered = hours.OrderBy(h => h.StartedAt).ToList();
        var gaps = await db.ArchiveGaps.ToListAsync(cancellationToken);
        foreach (var gap in gaps.Where(g => g.EndedAt is null))
        {
            // Le trou « arrêté » que l'enregistreur ouvre commence à la fin du dernier fichier : il prend la suite.
            var next = ordered.FirstOrDefault(h => h.StartedAt > gap.StartedAt)?.StartedAt;
            var last = ordered.LastOrDefault()?.EndedAt;
            gap.EndedAt = gap.Cause == ArchiveGapCause.Fallback ? last : next;
            if (gap.EndedAt is null || gap.EndedAt <= gap.StartedAt)
            {
                db.ArchiveGaps.Remove(gap);
            }
        }

        // Base en panne puis arrêt : les trous entre les fichiers retrouvés n'ont jamais été inscrits.
        for (var i = 1; i < ordered.Count; i++)
        {
            var (before, after) = (ordered[i - 1], ordered[i]);
            if ((added.Contains(before) || added.Contains(after))
                && after.StartedAt - before.EndedAt > ArchiveRules.Tolerance
                && !gaps.Any(g => g.Cause != ArchiveGapCause.Fallback
                    && g.StartedAt < after.StartedAt && (g.EndedAt ?? after.StartedAt) > before.EndedAt))
            {
                db.ArchiveGaps.Add(new()
                {
                    StationId = stationId,
                    StartedAt = before.EndedAt,
                    EndedAt = after.StartedAt,
                    Cause = ArchiveGapCause.Stream,
                });
            }
        }
    }

    private async Task AlertAsync(Guid stationId, CancellationToken cancellationToken)
    {
        var limit = timeProvider.GetUtcNow() - AlertAfter;
        var gaps = await db.ArchiveGaps
            .Where(g => g.EndedAt == null && g.AlertedAt == null && g.StartedAt < limit)
            .ToListAsync(cancellationToken);
        if (gaps.Count == 0)
        {
            return;
        }

        var recipients = await db.Users
            .Where(u => u.StationId == stationId && u.IsActive
                && u.Grants.Any(g => g.Role == Role.Admin || g.Role == Role.StationManager))
            .ToListAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        foreach (var gap in gaps)
        {
            var data = new Dictionary<string, string>
            {
                ["from"] = await db.LocalDateAsync(timeProvider, gap.StartedAt, cancellationToken),
                ["cause"] = ServerTexts.Get($"archive.cause.{gap.Cause}"),
            };
            foreach (var user in recipients)
            {
                await notifications.NotifyAsync(user, NotificationType.ArchiveInterrupted, data, cancellationToken);
            }

            gap.AlertedAt = timeProvider.GetUtcNow();
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private Task<Guid?> StationAsync(CancellationToken cancellationToken) =>
        db.Stations.OrderBy(s => s.CreatedAt).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(cancellationToken);
}
