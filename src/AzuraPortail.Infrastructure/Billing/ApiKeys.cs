using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Billing;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Billing;

/// <summary>Clés d'API de la facturation : créées, reconnues, révoquées. Jamais écrites dans un journal.</summary>
public sealed class ApiKeys(PortalDbContext db, AuditLog audit, TimeProvider timeProvider)
{
    public const int MaxNameLength = 100;

    /// <summary>Se reconnaît d'un coup d'œil, et dans une analyse de secrets.</summary>
    public const string Prefix = "azp_";

    /// <summary>La dernière utilisation n'est pas réécrite à chaque appel.</summary>
    public static readonly TimeSpan SeenInterval = TimeSpan.FromMinutes(1);

    /// <summary>La clé en clair n'est rendue qu'ici, une seule fois.</summary>
    public async Task<(ApiKey Key, string Token)> CreateAsync(string name, CancellationToken cancellationToken)
    {
        var token = Prefix + SecretToken.Create();
        var key = new ApiKey
        {
            StationId = await db.Stations.Select(s => s.Id).SingleAsync(cancellationToken),
            Name = name.Trim(),
            TokenHash = SecretToken.Hash(token),
        };
        db.ApiKeys.Add(key);
        audit.Add(key.StationId, AuditActions.ApiKeyCreated, "api_key", key.Id, key.Name);
        await db.SaveChangesAsync(cancellationToken);
        return (key, token);
    }

    public async Task<ApiKey?> FindAsync(string token, CancellationToken cancellationToken)
    {
        var tokenHash = SecretToken.Hash(token);
        var key = await db.ApiKeys.AsNoTracking()
            .SingleOrDefaultAsync(k => k.TokenHash == tokenHash && k.RevokedAt == null, cancellationToken);
        var now = timeProvider.GetUtcNow();
        if (key is not null && !(now - key.LastUsedAt < SeenInterval))
        {
            await db.ApiKeys.Where(k => k.Id == key.Id).ExecuteUpdateAsync(
                update => update.SetProperty(k => k.LastUsedAt, now), cancellationToken);
        }

        return key;
    }

    /// <summary>Faux si la clé n'existe pas. Révoquer deux fois ne change rien.</summary>
    public async Task<bool> RevokeAsync(Guid id, CancellationToken cancellationToken)
    {
        if (await db.ApiKeys.SingleOrDefaultAsync(k => k.Id == id, cancellationToken) is not { } key)
        {
            return false;
        }

        if (key.RevokedAt is null)
        {
            key.RevokedAt = timeProvider.GetUtcNow();
            key.TokenHash = null;
            audit.Add(key.StationId, AuditActions.ApiKeyRevoked, "api_key", key.Id, key.Name);
            await db.SaveChangesAsync(cancellationToken);
        }

        return true;
    }
}
