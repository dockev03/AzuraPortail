using AzuraPortail.Core;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Setup;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Setup;

/// <param name="Admins">Admins en service : mot de passe choisi et double authentification active.</param>
public sealed record SetupState(SetupStep Done, bool Dismissed, int Admins);

/// <summary>Avancement de l'assistant de première configuration (INS-05).</summary>
public sealed class SetupService(PortalDbContext db, AuditLog audit)
{
    /// <summary>Nul avant la création de la station.</summary>
    public async Task<SetupState?> FindAsync(CancellationToken cancellationToken)
    {
        if (await db.Stations.AsNoTracking().SingleOrDefaultAsync(cancellationToken) is not { } station)
        {
            return null;
        }

        var admins = await db.Users.CountAsync(
            u => u.IsActive && u.PasswordHash != null && db.UserOtps.Any(o => o.UserId == u.Id && o.Secret != null)
                && u.Grants.Any(g => g.Role == Role.Admin),
            cancellationToken);
        return new(station.SetupDone, station.SetupDismissed, admins);
    }

    public async Task SetStepAsync(SetupStep step, bool done, CancellationToken cancellationToken)
    {
        var station = await db.Stations.SingleAsync(cancellationToken);
        var next = done ? station.SetupDone | step : station.SetupDone & ~step;
        if (next == station.SetupDone)
        {
            return;
        }

        var before = Snapshot(station);
        station.SetupDone = next;
        Record(station, before);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task SetDismissedAsync(bool dismissed, CancellationToken cancellationToken)
    {
        var station = await db.Stations.SingleAsync(cancellationToken);
        if (station.SetupDismissed == dismissed)
        {
            return;
        }

        var before = Snapshot(station);
        station.SetupDismissed = dismissed;
        Record(station, before);
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Note le résultat d'un essai de liaison et met l'étape à jour d'après lui.</summary>
    public async Task RecordTestAsync(SetupStep step, string? failure, CancellationToken cancellationToken)
    {
        var station = await db.Stations.SingleAsync(cancellationToken);
        audit.Add(
            station.Id, AuditActions.SetupLinkTested, "station", station.Id, station.Name,
            after: new { Link = step.ToString(), Result = failure ?? "ok" });
        await db.SaveChangesAsync(cancellationToken);
        await SetStepAsync(step, failure is null, cancellationToken);
    }

    private void Record(Station station, object before) =>
        audit.Add(
            station.Id, AuditActions.SetupProgressChanged, "station", station.Id, station.Name,
            before, Snapshot(station));

    private static object Snapshot(Station station) =>
        new { Done = SetupSteps.In(station.SetupDone).Select(s => s.ToString()).ToArray(), station.SetupDismissed };
}
