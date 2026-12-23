using AzuraPortail.Core.Access;
using AzuraPortail.Core.Accounts;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AzuraPortail.Infrastructure.Accounts;

public enum AccountError
{
    NotFound,
    EmailTaken,
    InvalidRoles,
    LastAdmin,
    AccountDisabled,
    InvitationInvalid,
    PasswordRejected,
}

/// <summary>Gestion des comptes. Les droits de l'appelant sont contrôlés par la route.</summary>
public sealed class AccountService(PortalDbContext db, InvitationService invitations, TimeProvider timeProvider)
{
    public async Task<(AccountError? Error, AppUser? User, IssuedInvitation? Invitation)> InviteAsync(
        string email,
        string name,
        IReadOnlyCollection<Grant> grants,
        CancellationToken cancellationToken)
    {
        await using var transaction = await LockAsync(cancellationToken);
        if (!await AreValidAsync(grants, cancellationToken))
        {
            return (AccountError.InvalidRoles, null, null);
        }

        var normalized = AppUser.NormalizeEmail(email);
        if (await db.Users.AnyAsync(u => u.Email == normalized, cancellationToken))
        {
            return (AccountError.EmailTaken, null, null);
        }

        var user = new AppUser
        {
            StationId = await db.Stations.Select(s => s.Id).SingleAsync(cancellationToken),
            Email = normalized,
            Name = name.Trim(),
        };
        user.Grants.AddRange(grants.Distinct().Select(grant => ToEntity(user, grant)));
        db.Users.Add(user);
        var invitation = await invitations.IssueAsync(user, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (null, user, invitation);
    }

    /// <summary>Nouveau lien (invitation expirée ou mot de passe oublié). Ferme les sessions ouvertes.</summary>
    public async Task<(AccountError? Error, IssuedInvitation? Invitation)> RenewInvitationAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var transaction = await LockAsync(cancellationToken);
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is not { IsActive: true })
        {
            return (user is null ? AccountError.NotFound : AccountError.AccountDisabled, null);
        }

        var invitation = await invitations.IssueAsync(user, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await db.RevokeSessionsAsync(user.Id, timeProvider.GetUtcNow(), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (null, invitation);
    }

    public Task<AccountError?> UpdateAsync(
        Guid userId,
        string name,
        bool isActive,
        CancellationToken cancellationToken) =>
        ChangeAsync(
            userId,
            user =>
            {
                user.Name = name.Trim();
                user.IsActive = isActive;
            },
            closeAccess: !isActive,
            cancellationToken);

    public async Task<AccountError?> SetRolesAsync(
        Guid userId,
        IReadOnlyCollection<Grant> grants,
        CancellationToken cancellationToken)
    {
        if (!await AreValidAsync(grants, cancellationToken))
        {
            return AccountError.InvalidRoles;
        }

        return await ChangeAsync(
            userId,
            user =>
            {
                user.Grants.RemoveAll(existing => !grants.Contains(new Grant(existing.Role, existing.ShowId)));
                var missing = grants.Distinct()
                    .Except(user.Grants.Select(existing => new Grant(existing.Role, existing.ShowId)))
                    .Select(grant => ToEntity(user, grant))
                    .ToList();
                user.Grants.AddRange(missing);

                // Clés fixées à la création : sans cela, EF les croirait déjà en base.
                db.RoleGrants.AddRange(missing);
            },
            closeAccess: false,
            cancellationToken);
    }

    public Task<AccountError?> DeleteAsync(Guid userId, CancellationToken cancellationToken) =>
        ChangeAsync(
            userId,
            user => user.DeletedAt = timeProvider.GetUtcNow(),
            closeAccess: true,
            cancellationToken);

    public async Task<AccountError?> RevokeSessionsAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (!await db.Users.AnyAsync(u => u.Id == userId, cancellationToken))
        {
            return AccountError.NotFound;
        }

        await db.RevokeSessionsAsync(userId, timeProvider.GetUtcNow(), cancellationToken);
        return null;
    }

    private async Task<AccountError?> ChangeAsync(
        Guid userId,
        Action<AppUser> change,
        bool closeAccess,
        CancellationToken cancellationToken)
    {
        await using var transaction = await LockAsync(cancellationToken);
        var user = await db.Users.Include(u => u.Grants)
            .SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return AccountError.NotFound;
        }

        var hadWorkingAdmin = await HasWorkingAdminAsync(cancellationToken);
        change(user);
        await db.SaveChangesAsync(cancellationToken);
        if (hadWorkingAdmin && !await HasWorkingAdminAsync(cancellationToken))
        {
            return AccountError.LastAdmin; // Transaction abandonnée.
        }

        if (closeAccess)
        {
            await db.RevokeSessionsAsync(user.Id, timeProvider.GetUtcNow(), cancellationToken);
            await db.Invitations.Where(i => i.UserId == user.Id).ExecuteDeleteAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>Un admin invité qui n'a pas encore choisi son mot de passe ne compte pas.</summary>
    internal Task<bool> HasWorkingAdminAsync(CancellationToken cancellationToken) =>
        db.Users.AnyAsync(
            u => u.IsActive && u.PasswordHash != null && u.Grants.Any(g => g.Role == Role.Admin),
            cancellationToken);

    /// <summary>
    /// Verrouille la ligne de la station : les changements de comptes passent un par un, sinon deux
    /// admins pourraient se retirer mutuellement au même instant.
    /// </summary>
    internal async Task<IDbContextTransaction> LockAsync(CancellationToken cancellationToken)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT id FROM station FOR UPDATE", cancellationToken);
        return transaction;
    }

    internal static RoleGrant ToEntity(AppUser user, Grant grant) => new()
    {
        StationId = user.StationId,
        UserId = user.Id,
        Role = grant.Role,
        ShowId = grant.ShowId,
    };

    private async Task<bool> AreValidAsync(IReadOnlyCollection<Grant> grants, CancellationToken cancellationToken)
    {
        if (grants.Any(g => !Enum.IsDefined(g.Role)
            || (g.ShowId is not null && !AccessMatrix.CanBeLimitedToShow(g.Role))))
        {
            return false;
        }

        var shows = grants.Select(g => g.ShowId).OfType<Guid>().Distinct().ToList();
        return shows.Count == await db.Shows.CountAsync(s => shows.Contains(s.Id), cancellationToken);
    }
}
