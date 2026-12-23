using AzuraPortail.Core.Accounts;
using AzuraPortail.Core.Audit;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Accounts;

/// <summary>Le jeton n'est connu qu'ici, au moment de la création.</summary>
public sealed record IssuedInvitation(string Token, DateTimeOffset ExpiresAt);

/// <summary>Liens à usage unique : première connexion ou mot de passe oublié.</summary>
public sealed class InvitationService(
    PortalDbContext db,
    PasswordHasher hasher,
    AuditActor actor,
    AuditLog audit,
    TimeProvider timeProvider)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(48);

    /// <summary>Remplace le lien précédent. Écrit au prochain enregistrement de l'appelant.</summary>
    internal async Task<IssuedInvitation> IssueAsync(AppUser user, CancellationToken cancellationToken)
    {
        await db.Invitations.Where(i => i.UserId == user.Id).ExecuteDeleteAsync(cancellationToken);
        var issued = new IssuedInvitation(SecretToken.Create(), timeProvider.GetUtcNow() + Lifetime);
        db.Invitations.Add(new UserInvitation
        {
            StationId = user.StationId,
            UserId = user.Id,
            TokenHash = SecretToken.Hash(issued.Token),
            ExpiresAt = issued.ExpiresAt,
        });
        return issued;
    }

    /// <summary>Enregistre le mot de passe, consomme le lien et ferme les sessions ouvertes.</summary>
    public async Task<AccountError?> AcceptAsync(string token, string password, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var hash = SecretToken.Hash(token);
        var valid = db.Invitations.Where(i => i.TokenHash == hash && i.ExpiresAt > now);
        var user = await db.Users.AsNoTracking()
            .SingleOrDefaultAsync(u => u.IsActive && valid.Any(i => i.UserId == u.Id), cancellationToken);
        if (user is null)
        {
            return AccountError.InvitationInvalid;
        }

        if (!PasswordPolicy.IsAcceptable(password, user.Email))
        {
            return AccountError.PasswordRejected;
        }

        var passwordHash = await hasher.HashAsync(password, cancellationToken);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await valid.ExecuteDeleteAsync(cancellationToken) == 0)
        {
            return AccountError.InvitationInvalid; // Utilisé entre-temps par une autre requête.
        }

        await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(
            set => set.SetProperty(u => u.PasswordHash, passwordHash).SetProperty(u => u.UpdatedAt, now),
            cancellationToken);
        await db.RevokeSessionsAsync(user.Id, now, cancellationToken);
        actor.Set(user.Id, user.Name);
        audit.Add(user.StationId, AuditActions.AccountPasswordSet, "account", user.Id, user.Email);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }
}
