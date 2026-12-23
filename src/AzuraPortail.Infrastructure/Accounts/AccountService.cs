using System.Text.Json;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Accounts;
using AzuraPortail.Core.Audit;
using AzuraPortail.Infrastructure.Audit;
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
public sealed class AccountService(
    PortalDbContext db,
    InvitationService invitations,
    AuditLog audit,
    InvitationMail invitationMail,
    TimeProvider timeProvider)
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
        Log(AuditActions.AccountInvited, user, null, await SnapshotAsync(user, cancellationToken));
        await db.SaveChangesAsync(cancellationToken);
        await invitationMail.EnqueueAsync(user, invitation, cancellationToken);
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
        Log(AuditActions.AccountLinkRenewed, user);
        await db.SaveChangesAsync(cancellationToken);
        await db.RevokeSessionsAsync(user.Id, timeProvider.GetUtcNow(), cancellationToken);
        await invitationMail.EnqueueAsync(user, invitation, cancellationToken);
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
            AuditActions.AccountUpdated,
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
            AuditActions.AccountRolesChanged,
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
            AuditActions.AccountDeleted,
            user => user.DeletedAt = timeProvider.GetUtcNow(),
            closeAccess: true,
            cancellationToken);

    public async Task<AccountError?> RevokeSessionsAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return AccountError.NotFound;
        }

        await db.RevokeSessionsAsync(userId, timeProvider.GetUtcNow(), cancellationToken);
        Log(AuditActions.AccountSessionsRevoked, user);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    private async Task<AccountError?> ChangeAsync(
        Guid userId,
        string action,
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
        var before = await SnapshotAsync(user, cancellationToken);
        change(user);
        var after = await SnapshotAsync(user, cancellationToken);
        if (action == AuditActions.AccountDeleted)
        {
            Log(action, user, before);
        }
        else if (!before.Matches(after))
        {
            Log(action, user, before, after);
        }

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

    private void Log(string action, AppUser user, AccountSnapshot? before = null, AccountSnapshot? after = null)
    {
        audit.Add(user.StationId, action, "account", user.Id, user.Email, before, after);
    }

    /// <summary>Ce que le journal garde d'un compte : jamais le mot de passe.</summary>
    private async Task<AccountSnapshot> SnapshotAsync(AppUser user, CancellationToken cancellationToken)
    {
        var showIds = user.Grants.Select(g => g.ShowId).OfType<Guid>().ToList();
        var shows = await db.Shows.IgnoreQueryFilters()
            .Where(s => showIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
        var roles = user.Grants
            .Select(g => new RoleSnapshot(JsonNamingPolicy.SnakeCaseLower.ConvertName(g.Role.ToString()), g.ShowId, g.ShowId is { } id ? shows.GetValueOrDefault(id) : null))
            .OrderBy(r => r.Role, StringComparer.Ordinal).ThenBy(r => r.ShowId)
            .ToList();
        return new AccountSnapshot(user.Email, user.Name, user.IsActive, roles);
    }

    private sealed record RoleSnapshot(string Role, Guid? ShowId, string? Show);

    private sealed record AccountSnapshot(string Email, string Name, bool IsActive, IReadOnlyList<RoleSnapshot> Roles)
    {
        public bool Matches(AccountSnapshot other) =>
            Name == other.Name && IsActive == other.IsActive && Roles.SequenceEqual(other.Roles);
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
