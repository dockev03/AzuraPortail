using System.Globalization;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Maintenance;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Mail;
using AzuraPortail.Infrastructure.Notifications;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Schedules;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Maintenance;

/// <summary>Ce que <c>azuraportail.sh</c> demande au portail pour sauvegarder et mettre à jour (INS-03, INS-04).</summary>
public sealed class MaintenanceService(
    PortalDbContext db,
    IAzuraCastClient azuraCast,
    ScheduleService schedules,
    NotificationService notifications,
    AuditLog audit,
    TimeProvider timeProvider)
{
    /// <summary>
    /// AzuraCast est interrogé ici, sans se fier au dernier relevé : le worker peut être arrêté.
    /// </summary>
    public async Task<UpdateVerdict> CheckUpdateAsync(CancellationToken cancellationToken)
    {
        if (await db.Stations.AsNoTracking().OrderBy(s => s.CreatedAt).FirstOrDefaultAsync(cancellationToken)
            is not { } station)
        {
            return UpdateVerdict.Allowed; // Installation pas finie : aucune antenne à protéger.
        }

        if (StationClock.TryCreate(station.TimeZone, timeProvider) is not { } clock)
        {
            return UpdateVerdict.Unknown;
        }

        bool? live;
        try
        {
            live = (await azuraCast.GetNowPlayingAsync(cancellationToken)).Live.IsLive;
        }
        catch (AzuraCastException exception)
        {
            live = exception.Code == AzuraCastErrors.NotConfigured ? false : null;
        }

        return UpdateRules.Judge(
            live,
            await db.LiveSessions.AnyAsync(s => s.StationId == station.Id && s.EndedAt == null, cancellationToken),
            await db.LiveSignals.AsNoTracking().Where(s => s.StationId == station.Id).ToListAsync(cancellationToken),
            (await schedules.PublishedAsync(cancellationToken))?.ToContent(),
            clock,
            timeProvider.GetUtcNow());
    }

    /// <summary>Migrations de la base inconnues de cette version : elle est trop ancienne pour cette base.</summary>
    public async Task<IReadOnlyList<string>> UnknownMigrationsAsync(CancellationToken cancellationToken) =>
        [.. (await db.Database.GetAppliedMigrationsAsync(cancellationToken)).Except(db.Database.GetMigrations())];

    /// <summary>
    /// Base revenue en arrière : ce qui a été fermé depuis se rouvrirait. Sessions, appareils de confiance et liens
    /// d'invitation sont effacés, et les e-mails en attente abandonnés, car ils sont peut-être déjà partis.
    /// </summary>
    public async Task CleanRestoredAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Sessions.ExecuteDeleteAsync(cancellationToken);
        await db.TrustedDevices.ExecuteDeleteAsync(cancellationToken);
        await db.Invitations.ExecuteDeleteAsync(cancellationToken);
        await db.Jobs.Where(j => j.Type == SendMail.Type).ExecuteDeleteAsync(cancellationToken);
        if (await db.Stations.AsNoTracking().OrderBy(s => s.CreatedAt).FirstOrDefaultAsync(cancellationToken)
            is { } station)
        {
            audit.Add(station.Id, AuditActions.StationDataRestored, "station", station.Id, station.Name);
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Prévient les admins qu'une sauvegarde ou son essai a échoué.</summary>
    /// <param name="type">Un genre de <see cref="NotificationType"/>.</param>
    public async Task AlertAsync(string type, CancellationToken cancellationToken)
    {
        var station = await db.Stations.AsNoTracking().OrderBy(s => s.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (station is null || StationClock.TryCreate(station.TimeZone, timeProvider) is not { } clock)
        {
            return;
        }

        var data = new Dictionary<string, string>
        {
            ["at"] = clock.ToLocal(clock.UtcNow).ToString("dd/MM 'à' HH:mm", CultureInfo.InvariantCulture),
        };
        var admins = await db.Users
            .Where(u => u.IsActive && u.Grants.Any(g => g.Role == Role.Admin && g.ShowId == null))
            .ToListAsync(cancellationToken);
        foreach (var admin in admins)
        {
            await notifications.NotifyAsync(admin, type, data, cancellationToken);
        }
    }
}
