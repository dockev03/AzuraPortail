using AzuraPortail.Core.Access;
using AzuraPortail.Core.Accounts;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Accounts;

public sealed record OpenedSession(Guid UserId, string Token, DateTimeOffset ExpiresAt);

/// <summary>État du second facteur dans une session.</summary>
/// <param name="Active">La personne a activé la double authentification.</param>
/// <param name="Pending">Mot de passe accepté, code encore attendu : aucun droit.</param>
/// <param name="HasRecentCode">Un code vient d'être saisi : les actions sensibles sont ouvertes.</param>
public sealed record SessionOtp(bool Active, bool Pending, bool HasRecentCode);

/// <summary>La personne connectée et ses droits, relus en base à chaque requête.</summary>
public sealed record SignedInUser(
    Guid SessionId,
    Guid UserId,
    string Email,
    string Name,
    IReadOnlyList<Grant> Grants,
    EffectiveRights Rights,
    SessionOtp Otp);

public sealed class SessionService(
    PortalDbContext db,
    PasswordHasher hasher,
    TrustedDeviceService trustedDevices,
    TimeProvider timeProvider)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(12);

    /// <summary>Temps laissé pour saisir le code après le mot de passe.</summary>
    public static readonly TimeSpan PendingLifetime = TimeSpan.FromMinutes(10);

    /// <summary>Durée pendant laquelle un code ouvre les actions sensibles.</summary>
    public static readonly TimeSpan RecentCode = TimeSpan.FromMinutes(10);

    /// <summary>Null dans tous les cas de refus, sans dire lequel.</summary>
    public async Task<OpenedSession?> OpenAsync(
        string email,
        string password,
        string? trustedDevice,
        CancellationToken cancellationToken)
    {
        var normalized = AppUser.NormalizeEmail(email);
        var user = await db.Users.AsNoTracking()
            .SingleOrDefaultAsync(u => u.Email == normalized && u.IsActive, cancellationToken);
        if (!await hasher.VerifyAsync(user?.PasswordHash, password, cancellationToken) || user is null)
        {
            return null;
        }

        var now = timeProvider.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Le mot de passe ou le compte a pu changer pendant le calcul.
        var updated = await db.Users
            .Where(u => u.Id == user.Id && u.IsActive && u.PasswordHash == user.PasswordHash)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.LastLoginAt, now), cancellationToken);
        if (updated == 0)
        {
            return null;
        }

        var pending = await db.UserOtps.AnyAsync(o => o.UserId == user.Id && o.Secret != null, cancellationToken)
            && !await trustedDevices.IsTrustedAsync(user.Id, trustedDevice, cancellationToken);
        var opened = new OpenedSession(
            user.Id, SecretToken.Create(), now + (pending ? PendingLifetime : Lifetime));
        db.Sessions.Add(new UserSession
        {
            StationId = user.StationId,
            UserId = user.Id,
            TokenHash = SecretToken.Hash(opened.Token),
            ExpiresAt = opened.ExpiresAt,
            OtpPassedAt = pending ? null : now,
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return opened;
    }

    public async Task<SignedInUser?> FindAsync(string token, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var hash = SecretToken.Hash(token);
        var found = await (
            from session in db.Sessions
            where session.TokenHash == hash && session.RevokedAt == null && session.ExpiresAt > now
            join user in db.Users on session.UserId equals user.Id
            where user.IsActive
            select new
            {
                SessionId = session.Id,
                user.Id,
                user.Email,
                user.Name,
                session.OtpPassedAt,
                session.OtpCodeAt,
                OtpActive = db.UserOtps.Any(o => o.UserId == user.Id && o.Secret != null),
                Grants = user.Grants.Select(g => new { g.Role, g.ShowId }).ToList(),
            })
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        if (found is null)
        {
            return null;
        }

        var otp = new SessionOtp(
            found.OtpActive,
            found.OtpActive && found.OtpPassedAt is null,
            found.OtpActive && found.OtpCodeAt > now - RecentCode);

        // Code attendu : la session ne porte aucun rôle, donc aucun droit.
        List<Grant> grants = otp.Pending ? [] : [.. found.Grants.Select(g => new Grant(g.Role, g.ShowId))];
        return new SignedInUser(
            found.SessionId, found.Id, found.Email, found.Name, grants, new EffectiveRights(grants, otp.Active), otp);
    }

    public Task CloseAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        return db.Sessions.Where(s => s.Id == sessionId && s.RevokedAt == null).ExecuteUpdateAsync(
            set => set.SetProperty(s => s.RevokedAt, now).SetProperty(s => s.UpdatedAt, now), cancellationToken);
    }
}

internal static class SessionRevocation
{
    /// <summary>
    /// Ferme les sessions et oublie les appareils de confiance. <paramref name="except"/> : session gardée.
    /// </summary>
    public static async Task RevokeSessionsAsync(
        this PortalDbContext db,
        Guid userId,
        DateTimeOffset now,
        CancellationToken cancellationToken,
        Guid? except = null)
    {
        await db.TrustedDevices.Where(d => d.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await db.Sessions.Where(s => s.UserId == userId && s.RevokedAt == null && s.Id != except).ExecuteUpdateAsync(
            set => set.SetProperty(s => s.RevokedAt, now).SetProperty(s => s.UpdatedAt, now), cancellationToken);
    }
}
