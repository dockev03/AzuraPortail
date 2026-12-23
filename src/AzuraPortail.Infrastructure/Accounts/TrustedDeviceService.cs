using AzuraPortail.Core.Accounts;
using AzuraPortail.Infrastructure.Notifications;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Accounts;

/// <summary>Navigateurs dispensés de code à la connexion, jamais pour une action sensible.</summary>
public sealed class TrustedDeviceService(PortalDbContext db, TimeProvider timeProvider)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);

    /// <summary>Renvoie le jeton à garder dans le navigateur.</summary>
    public async Task<string> TrustAsync(Guid userId, string? userAgent, CancellationToken cancellationToken)
    {
        var token = SecretToken.Create();
        db.TrustedDevices.Add(new TrustedDevice
        {
            StationId = await db.Stations.Select(s => s.Id).SingleAsync(cancellationToken),
            UserId = userId,
            TokenHash = SecretToken.Hash(token),
            Name = DeviceService.DeviceName(userAgent),
            ExpiresAt = timeProvider.GetUtcNow() + Lifetime,
        });
        await db.SaveChangesAsync(cancellationToken);
        return token;
    }

    public async Task<bool> IsTrustedAsync(Guid userId, string? token, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(token))
        {
            return false;
        }

        var now = timeProvider.GetUtcNow();
        var hash = SecretToken.Hash(token);
        return await db.TrustedDevices.AnyAsync(
            d => d.UserId == userId && d.TokenHash == hash && d.ExpiresAt > now, cancellationToken);
    }

    public async Task<bool> RevokeAsync(Guid userId, Guid deviceId, CancellationToken cancellationToken) =>
        await db.TrustedDevices.Where(d => d.Id == deviceId && d.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken) == 1;
}
