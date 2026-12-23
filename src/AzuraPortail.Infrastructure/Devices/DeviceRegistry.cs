using System.Security.Cryptography;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Devices;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Devices;

/// <summary>Le jeton et le code sont rendus une seule fois.</summary>
public sealed record PairedDevice(Device Device, string Token);

/// <summary>Association, reconnaissance et révocation des appareils du studio.</summary>
public sealed class DeviceRegistry(
    PortalDbContext db,
    AuditLog audit,
    AuditActor actor,
    TimeProvider timeProvider)
{
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(10);

    /// <summary>La dernière activité n'est pas réécrite à chaque appel.</summary>
    public static readonly TimeSpan SeenInterval = TimeSpan.FromMinutes(1);

    public const int MaxNameLength = 100;

    public const int MaxVersionLength = 50;

    // Sans 0, O, 1, I ni L : le code est recopié à la main.
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    private const int CodeLength = 8;

    public async Task<(Device Device, string Code)> CreateAsync(
        string name,
        DeviceKind kind,
        CancellationToken cancellationToken)
    {
        var code = new string(RandomNumberGenerator.GetItems<char>(Alphabet, CodeLength));
        var device = new Device
        {
            StationId = await db.Stations.Select(s => s.Id).SingleAsync(cancellationToken),
            Name = name.Trim(),
            Kind = kind,
            CodeHash = SecretToken.Hash(code),
            CodeExpiresAt = timeProvider.GetUtcNow() + CodeLifetime,
        };
        db.Devices.Add(device);
        audit.Add(
            device.StationId, AuditActions.DeviceCreated, "device", device.Id, device.Name,
            after: Snapshot(device));
        await db.SaveChangesAsync(cancellationToken);
        return (device, $"{code[..4]}-{code[4..]}");
    }

    /// <summary>Nul : code faux, expiré, déjà utilisé ou appareil révoqué, sans distinction.</summary>
    public async Task<PairedDevice?> PairAsync(string code, string? version, CancellationToken cancellationToken)
    {
        var codeHash = SecretToken.Hash(Normalize(code));
        var token = SecretToken.Create();
        var tokenHash = SecretToken.Hash(token);
        var now = timeProvider.GetUtcNow();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Une seule requête lit et consomme le code : deux envois simultanés, un seul jeton.
        var claimed = await db.Devices
            .Where(d => d.CodeHash == codeHash && d.CodeExpiresAt > now && d.RevokedAt == null)
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(d => d.CodeHash, (byte[]?)null)
                    .SetProperty(d => d.CodeExpiresAt, (DateTimeOffset?)null)
                    .SetProperty(d => d.TokenHash, tokenHash)
                    .SetProperty(d => d.PairedAt, now)
                    .SetProperty(d => d.LastSeenAt, now)
                    .SetProperty(d => d.Version, version)
                    .SetProperty(d => d.UpdatedAt, now),
                cancellationToken);
        if (claimed != 1)
        {
            return null;
        }

        var device = await db.Devices.AsNoTracking()
            .SingleAsync(d => d.TokenHash == tokenHash, cancellationToken);
        actor.Set(device.Id, device.Name);
        audit.Add(
            device.StationId, AuditActions.DevicePaired, "device", device.Id, device.Name,
            after: Snapshot(device));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new PairedDevice(device, token);
    }

    /// <summary>Appareil du jeton, et note de son activité.</summary>
    public async Task<Device?> FindAsync(string token, CancellationToken cancellationToken)
    {
        var tokenHash = SecretToken.Hash(token);
        var device = await db.Devices.AsNoTracking()
            .SingleOrDefaultAsync(d => d.TokenHash == tokenHash && d.RevokedAt == null, cancellationToken);
        var now = timeProvider.GetUtcNow();
        if (device is not null && !(now - device.LastSeenAt < SeenInterval))
        {
            await db.Devices.Where(d => d.Id == device.Id).ExecuteUpdateAsync(
                update => update.SetProperty(d => d.LastSeenAt, now), cancellationToken);
        }

        return device;
    }

    /// <summary>Faux si l'appareil n'existe pas. Révoquer deux fois ne change rien.</summary>
    public async Task<bool> RevokeAsync(Guid id, CancellationToken cancellationToken)
    {
        if (await db.Devices.SingleOrDefaultAsync(d => d.Id == id, cancellationToken) is not { } device)
        {
            return false;
        }

        if (device.RevokedAt is null)
        {
            device.RevokedAt = timeProvider.GetUtcNow();
            device.CodeHash = null;
            device.CodeExpiresAt = null;
            device.TokenHash = null;
            audit.Add(
                device.StationId, AuditActions.DeviceRevoked, "device", device.Id, device.Name,
                before: Snapshot(device));
            await db.SaveChangesAsync(cancellationToken);
        }

        return true;
    }

    /// <summary>La casse, les espaces et les tirets ne comptent pas.</summary>
    private static string Normalize(string code) =>
        string.Concat(code.Where(c => c != '-' && !char.IsWhiteSpace(c))).ToUpperInvariant();

    private static DeviceSnapshot Snapshot(Device device) =>
        new(device.Name, device.Kind == DeviceKind.AntennaLive ? "antenna_live" : "encoder");

    private sealed record DeviceSnapshot(string Name, string Kind);
}
