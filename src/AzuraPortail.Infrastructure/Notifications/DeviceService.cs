using System.Globalization;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Notifications;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Notifications;

/// <summary>
/// Reconnaît le navigateur d'une connexion et alerte les admins et responsables d'antenne quand il est
/// nouveau. Aucune adresse IP n'est conservée. Sans rapport avec l'appareil « de confiance » de l'OTP.
/// </summary>
public sealed class DeviceService(PortalDbContext db, NotificationService notifications, TimeProvider timeProvider)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(400);

    public const int MaxDeviceNameLength = 200;

    /// <summary>Renvoie le jeton à garder dans le navigateur.</summary>
    public async Task<string> RecognizeAsync(
        Guid userId,
        string? token,
        string? userAgent,
        CancellationToken cancellationToken)
    {
        // Le jeton vient du navigateur : sa forme seule est acceptée, il ne sert qu'à se comparer.
        token = token is { Length: 43 } ? token : SecretToken.Create();
        var hash = SecretToken.Hash(token);
        var now = timeProvider.GetUtcNow();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var user = await db.Users.Include(u => u.Grants).SingleAsync(u => u.Id == userId, cancellationToken);
        var known = await db.KnownDevices
            .Where(d => d.UserId == userId && d.TokenHash == hash)
            .ExecuteUpdateAsync(
                set => set.SetProperty(d => d.LastSeenAt, now).SetProperty(d => d.UpdatedAt, now),
                cancellationToken);
        if (known == 0)
        {
            db.KnownDevices.Add(new KnownDevice
            {
                StationId = user.StationId,
                UserId = userId,
                TokenHash = hash,
                LastSeenAt = now,
            });
            await db.SaveChangesAsync(cancellationToken);
            if (user.Grants.Any(grant => AccessMatrix.RequiresOtp(grant.Role)))
            {
                await notifications.NotifyAsync(
                    user,
                    NotificationType.NewDevice,
                    new Dictionary<string, string>
                    {
                        ["date"] = await db.LocalDateAsync(timeProvider, now, cancellationToken),
                        ["device"] = DeviceName(userAgent),
                    },
                    cancellationToken);
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return token;
    }

    // Texte fourni par le navigateur, repris dans un e-mail : une seule ligne, courte.
    internal static string DeviceName(string? userAgent)
    {
        var name = new string([.. (userAgent ?? string.Empty).Where(c => !char.IsControl(c))]).Trim();
        return name.Length == 0 ? "?" : name[..Math.Min(name.Length, MaxDeviceNameLength)];
    }
}

internal static class StationDates
{
    /// <summary>Date à l'heure de la station, pour un e-mail.</summary>
    public static async Task<string> LocalDateAsync(
        this PortalDbContext db,
        TimeProvider timeProvider,
        DateTimeOffset instant,
        CancellationToken cancellationToken)
    {
        var timeZone = await db.Stations.Select(s => s.TimeZone).SingleAsync(cancellationToken);
        var local = StationClock.TryCreate(timeZone, timeProvider)?.ToLocal(instant) ?? instant;
        return local.ToString("dd/MM/yyyy HH:mm (zzz)", CultureInfo.InvariantCulture);
    }
}
