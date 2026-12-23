using AzuraPortail.Core;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Accounts;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Accounts;

public enum FirstAdminOutcome
{
    LinkCreated,

    /// <summary>Un admin est déjà en service : rien n'a été modifié.</summary>
    AlreadyDone,
    StationMissing,
    InvalidTimeZone,

    /// <summary>Nouveau lien demandé pour une adresse qui n'est pas celle d'un admin actif.</summary>
    NotAnAdmin,
}

public sealed record StationSettings(string Name, string TimeZone, string Language);

/// <summary>
/// Crée la station et son premier admin pendant l'installation, depuis le serveur seulement.
/// Relançable : sans effet dès qu'un admin est en service.
/// </summary>
public sealed class FirstAdminService(
    PortalDbContext db,
    AccountService accounts,
    InvitationService invitations,
    AuditLog audit,
    TimeProvider timeProvider)
{
    public async Task<(FirstAdminOutcome Outcome, IssuedInvitation? Invitation)> RunAsync(
        string email,
        string name,
        StationSettings? settings,
        bool newLink,
        CancellationToken cancellationToken)
    {
        if (await EnsureStationAsync(settings, cancellationToken) is { } failure)
        {
            return (failure, null);
        }

        await using var transaction = await accounts.LockAsync(cancellationToken);
        var normalized = AppUser.NormalizeEmail(email);
        var user = await db.Users.Include(u => u.Grants)
            .SingleOrDefaultAsync(u => u.Email == normalized, cancellationToken);

        if (await HasAdminWithPasswordAsync(cancellationToken))
        {
            if (!newLink)
            {
                return (FirstAdminOutcome.AlreadyDone, null);
            }

            if (user is not { IsActive: true } || !user.Grants.Any(g => g.Role == Role.Admin))
            {
                return (FirstAdminOutcome.NotAnAdmin, null);
            }
        }

        if (user is null)
        {
            user = new AppUser
            {
                StationId = await db.Stations.Select(s => s.Id).SingleAsync(cancellationToken),
                Email = normalized,
                Name = name,
            };
            db.Users.Add(user);
        }

        user.IsActive = true;
        if (!user.Grants.Any(g => g.Role == Role.Admin))
        {
            db.RoleGrants.Add(AccountService.ToEntity(user, new Grant(Role.Admin, null)));
        }

        var invitation = await invitations.IssueAsync(user, cancellationToken);
        audit.Add(user.StationId, AuditActions.FirstAdminLink, "account", user.Id, user.Email);
        await db.SaveChangesAsync(cancellationToken);
        await db.RevokeSessionsAsync(user.Id, timeProvider.GetUtcNow(), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (FirstAdminOutcome.LinkCreated, invitation);
    }

    /// <summary>
    /// Sans attendre la double authentification : sinon, relancer l'installation avec une autre adresse
    /// avant son activation créerait un second admin.
    /// </summary>
    private Task<bool> HasAdminWithPasswordAsync(CancellationToken cancellationToken) =>
        db.Users.AnyAsync(
            u => u.IsActive && u.PasswordHash != null && u.Grants.Any(g => g.Role == Role.Admin),
            cancellationToken);

    private async Task<FirstAdminOutcome?> EnsureStationAsync(
        StationSettings? settings,
        CancellationToken cancellationToken)
    {
        if (await db.Stations.AnyAsync(cancellationToken))
        {
            return null;
        }

        if (settings is null)
        {
            return FirstAdminOutcome.StationMissing;
        }

        if (StationClock.TryCreate(settings.TimeZone, timeProvider) is null)
        {
            return FirstAdminOutcome.InvalidTimeZone;
        }

        var station = new Station
        {
            Name = settings.Name,
            TimeZone = settings.TimeZone,
            Language = settings.Language,
        };
        db.Stations.Add(station);
        audit.Add(
            station.Id,
            AuditActions.StationCreated,
            "station",
            station.Id,
            station.Name,
            after: new { station.Name, station.TimeZone, station.Language });
        await db.SaveChangesAsync(cancellationToken);
        return null;
    }
}
