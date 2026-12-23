using System.Security.Cryptography;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Accounts;
using AzuraPortail.Core.Audit;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Accounts;

public enum OtpError
{
    Invalid,

    /// <summary>Trop d'échecs : voir la durée renvoyée.</summary>
    Blocked,
    NotActive,

    /// <summary>Un rôle de la personne l'exige.</summary>
    Mandatory,
}

/// <summary>Secret montré une fois, à enregistrer dans l'application.</summary>
public sealed record OtpSetup(string Secret, string Uri);

/// <summary>Résultat d'une saisie. <paramref name="RetryAfter"/> : seulement en cas de blocage.</summary>
public readonly record struct OtpCheck(OtpError? Error, TimeSpan RetryAfter = default);

/// <summary>Double authentification d'une personne : activation, codes, désactivation (SOC-05).</summary>
public sealed class OtpService(
    PortalDbContext db,
    SecretProtector protector,
    AuditLog audit,
    TimeProvider timeProvider)
{
    public const int RecoveryCodeCount = 10;

    private const int RecoveryCodeBytes = 10;

    /// <summary>Propose un nouveau secret. Rien ne change avant <see cref="ConfirmAsync"/>.</summary>
    public async Task<OtpSetup> StartAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var user = await LockUserAsync(userId, cancellationToken);
        var otp = await db.UserOtps.SingleOrDefaultAsync(o => o.UserId == userId, cancellationToken);
        if (otp is null)
        {
            otp = new UserOtp { StationId = user.StationId, UserId = userId };
            db.UserOtps.Add(otp);
        }

        var secret = RandomNumberGenerator.GetBytes(Totp.SecretLength);
        otp.PendingSecret = protector.Protect(secret, Context(userId));
        await db.SaveChangesAsync(cancellationToken);
        var station = await db.Stations.Select(s => s.Name).SingleAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new OtpSetup(Base32.Encode(secret), Totp.Uri(secret, station, user.Email));
    }

    /// <summary>
    /// Premier code du secret proposé : active, renouvelle les codes de secours et ferme les autres
    /// sessions. Renvoie les codes, ou nul si le code est faux.
    /// </summary>
    public async Task<IReadOnlyList<string>?> ConfirmAsync(
        Guid userId,
        Guid sessionId,
        string code,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var user = await LockUserAsync(userId, cancellationToken);
        var otp = await db.UserOtps.SingleOrDefaultAsync(o => o.UserId == userId, cancellationToken);
        var now = timeProvider.GetUtcNow();
        if (otp?.PendingSecret is not { } pending
            || Totp.Match(protector.Unprotect(pending, Context(userId)), Normalize(code), now, lastUsedStep: 0) is not { } step)
        {
            return null;
        }

        otp.Secret = pending;
        otp.PendingSecret = null;
        otp.ActivatedAt = now;
        otp.LastStep = step;
        otp.RecordSuccess();
        var codes = await ReplaceRecoveryCodesAsync(user, cancellationToken);
        audit.Add(user.StationId, AuditActions.OtpEnabled, "account", user.Id, user.Email);
        await db.SaveChangesAsync(cancellationToken);
        await db.RevokeSessionsAsync(userId, now, cancellationToken, except: sessionId);
        await MarkSessionAsync(sessionId, now, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return codes;
    }

    /// <summary>Contrôle un code de l'application ou un code de secours, et l'inscrit dans la session.</summary>
    public async Task<OtpCheck> VerifyAsync(
        Guid userId,
        Guid sessionId,
        string code,
        CancellationToken cancellationToken)
    {
        // La ligne de la personne est verrouillée : deux envois du même code passent l'un après l'autre.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var user = await LockUserAsync(userId, cancellationToken);
        var otp = await db.UserOtps.SingleOrDefaultAsync(
            o => o.UserId == userId && o.Secret != null, cancellationToken);
        if (otp is null)
        {
            return new(OtpError.NotActive);
        }

        var now = timeProvider.GetUtcNow();
        if (otp.BlockedUntil > now)
        {
            return new(OtpError.Blocked, otp.BlockedUntil.Value - now);
        }

        var accepted = await TryUseAsync(user, otp, code, now, cancellationToken);
        if (accepted)
        {
            otp.RecordSuccess();
            await MarkSessionAsync(sessionId, now, cancellationToken);
        }
        else
        {
            otp.RecordFailure(now);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return accepted
            ? default
            : otp.BlockedUntil > now
                ? new(OtpError.Blocked, otp.BlockedUntil.Value - now)
                : new(OtpError.Invalid);
    }

    /// <summary>Remplace les codes de secours. Nul si la double authentification n'est pas active.</summary>
    public async Task<IReadOnlyList<string>?> RenewRecoveryCodesAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var user = await LockUserAsync(userId, cancellationToken);
        if (!await db.UserOtps.AnyAsync(o => o.UserId == userId && o.Secret != null, cancellationToken))
        {
            return null;
        }

        var codes = await ReplaceRecoveryCodesAsync(user, cancellationToken);
        audit.Add(user.StationId, AuditActions.RecoveryCodesRenewed, "account", user.Id, user.Email);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return codes;
    }

    public async Task<OtpError?> DisableAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var user = await LockUserAsync(userId, cancellationToken);
        if (user.Grants.Any(grant => AccessMatrix.RequiresOtp(grant.Role)))
        {
            return OtpError.Mandatory;
        }

        if (!await db.DeleteOtpAsync(userId, cancellationToken))
        {
            return OtpError.NotActive;
        }

        await db.TrustedDevices.Where(d => d.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        audit.Add(user.StationId, AuditActions.OtpDisabled, "account", user.Id, user.Email);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    private async Task<bool> TryUseAsync(
        AppUser user,
        UserOtp otp,
        string code,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var typed = Normalize(code);
        if (typed.Length == Totp.Digits)
        {
            if (Totp.Match(protector.Unprotect(otp.Secret!, Context(user.Id)), typed, now, otp.LastStep) is not { } step)
            {
                return false;
            }

            otp.LastStep = step;
            return true;
        }

        var hash = SecretToken.Hash(typed);
        if (await db.RecoveryCodes.Where(c => c.UserId == user.Id && c.CodeHash == hash)
            .ExecuteDeleteAsync(cancellationToken) == 0)
        {
            return false;
        }

        audit.Add(user.StationId, AuditActions.RecoveryCodeUsed, "account", user.Id, user.Email);
        return true;
    }

    // 80 bits aléatoires par code : une empreinte simple suffit, comme pour un jeton.
    private async Task<IReadOnlyList<string>> ReplaceRecoveryCodesAsync(
        AppUser user,
        CancellationToken cancellationToken)
    {
        await db.RecoveryCodes.Where(c => c.UserId == user.Id).ExecuteDeleteAsync(cancellationToken);
        var codes = Enumerable.Range(0, RecoveryCodeCount)
            .Select(_ => Base32.Encode(RandomNumberGenerator.GetBytes(RecoveryCodeBytes)))
            .ToList();
        db.RecoveryCodes.AddRange(codes.Select(code => new RecoveryCode
        {
            StationId = user.StationId,
            UserId = user.Id,
            CodeHash = SecretToken.Hash(code),
        }));
        return [.. codes.Select(code => string.Join('-', code.Chunk(4).Select(part => new string(part))))];
    }

    /// <summary>Second facteur franchi. Une session en attente reçoit sa durée normale.</summary>
    private Task<int> MarkSessionAsync(Guid sessionId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.Sessions.Where(s => s.Id == sessionId && s.RevokedAt == null).ExecuteUpdateAsync(
            set => set
                .SetProperty(s => s.ExpiresAt, s => s.OtpPassedAt == null ? now + SessionService.Lifetime : s.ExpiresAt)
                .SetProperty(s => s.OtpPassedAt, s => s.OtpPassedAt ?? now)
                .SetProperty(s => s.OtpCodeAt, now)
                .SetProperty(s => s.UpdatedAt, now),
            cancellationToken);

    private async Task<AppUser> LockUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlAsync(
            $"SELECT id FROM app_user WHERE id = {userId} FOR UPDATE", cancellationToken);
        return await db.Users.Include(u => u.Grants).SingleAsync(u => u.Id == userId, cancellationToken);
    }

    // Espaces et tirets facilitent la saisie, ils ne comptent pas.
    private static string Normalize(string code) =>
        new string([.. code.Where(char.IsAsciiLetterOrDigit)]).ToUpperInvariant();

    private static string Context(Guid userId) => $"otp:{userId}";
}

internal static class OtpRemoval
{
    /// <summary>Efface le secret et les codes de secours. Faux si rien n'était actif.</summary>
    public static async Task<bool> DeleteOtpAsync(
        this PortalDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        await db.RecoveryCodes.Where(c => c.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        return await db.UserOtps.Where(o => o.UserId == userId && o.Secret != null)
            .ExecuteDeleteAsync(cancellationToken) == 1;
    }
}
