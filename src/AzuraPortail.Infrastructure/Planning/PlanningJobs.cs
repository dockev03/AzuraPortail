using AzuraPortail.Core.Planning;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Planning;

/// <summary>Demandes de remplacement et réservations face à la grille publiée.</summary>
public sealed class PlanningWatcher(PlanningService planning, BookingService bookings) : IJobHandler
{
    public const string Type = "planning.watch";

    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        await planning.ReconcileAsync(cancellationToken);
        await bookings.WatchAsync(cancellationToken);
    }
}

/// <summary>Efface chaque nuit le planning de plus de 12 mois (SECURITY.md, données personnelles).</summary>
public sealed class PurgePlanning(PortalDbContext db, TimeProvider timeProvider) : IJobHandler
{
    public const string Type = "planning.purge";

    public static readonly TimeOnly Time = new(4, 0);

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        var before = timeProvider.GetUtcNow().AddMonths(-PlanningRules.RetentionMonths);
        var day = DateOnly.FromDateTime(before.UtcDateTime);
        await db.Absences.IgnoreQueryFilters().Where(a => a.To < day).ExecuteDeleteAsync(cancellationToken);
        await db.Replacements.IgnoreQueryFilters().Where(r => r.Date < day).ExecuteDeleteAsync(cancellationToken);
        await db.StudioBookings.IgnoreQueryFilters().Where(b => b.EndsAt < before)
            .ExecuteDeleteAsync(cancellationToken);
    }
}
