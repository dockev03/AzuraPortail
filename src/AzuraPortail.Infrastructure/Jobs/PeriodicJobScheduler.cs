using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AzuraPortail.Infrastructure.Jobs;

/// <summary>Met en file les passages dus des tâches périodiques. Sans danger avec plusieurs workers.</summary>
public sealed partial class PeriodicJobScheduler(
    PortalDbContext db,
    JobQueue queue,
    IEnumerable<PeriodicJob> periodicJobs,
    TimeProvider timeProvider,
    ILogger<PeriodicJobScheduler> logger)
{
    public async Task EnqueueDueAsync(CancellationToken cancellationToken)
    {
        await queue.FailAbandonedAsync(cancellationToken);

        var station = await db.Stations.AsNoTracking()
            .OrderBy(s => s.CreatedAt)
            .Select(s => new { s.Id, s.TimeZone })
            .FirstOrDefaultAsync(cancellationToken);
        var clock = station is null ? null : StationClock.TryCreate(station.TimeZone, timeProvider);
        if (station is not null && clock is null)
        {
            LogUnknownTimeZone(station.TimeZone);
        }

        var now = timeProvider.GetUtcNow();
        foreach (var periodicJob in periodicJobs)
        {
            if (periodicJob.LatestSlot(now, clock) is { } slot)
            {
                await queue.EnqueuePeriodicAsync(
                    periodicJob.Type, slot, periodicJob.MaxAttempts, station?.Id, cancellationToken);
            }
        }
    }

    [LoggerMessage(LogLevel.Error, "Fuseau de la station inconnu : {TimeZone}. Tâches à heure locale en attente.")]
    private partial void LogUnknownTimeZone(string timeZone);
}
