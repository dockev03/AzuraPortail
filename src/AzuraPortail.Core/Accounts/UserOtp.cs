namespace AzuraPortail.Core.Accounts;

/// <summary>Double authentification d'une personne. Les secrets sont chiffrés, clé hors de la base.</summary>
public sealed class UserOtp : StationEntity
{
    private const int FailuresBeforeBlock = 5;

    private static readonly TimeSpan[] _blocks =
    [
        TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(60),
    ];

    public required Guid UserId { get; init; }

    /// <summary>Nul tant qu'aucun code n'a confirmé l'activation.</summary>
    public byte[]? Secret { get; set; }

    /// <summary>Secret proposé, pas encore confirmé. L'ancien reste valable jusque-là.</summary>
    public byte[]? PendingSecret { get; set; }

    public DateTimeOffset? ActivatedAt { get; set; }

    /// <summary>Dernier pas utilisé : ce code et les précédents sont refusés.</summary>
    public long LastStep { get; set; }

    public int Failures { get; set; }

    public DateTimeOffset? BlockedUntil { get; set; }

    /// <summary>Au 5e échec, puis à chacun des suivants : 1, 5, 15 et 60 min de blocage.</summary>
    public void RecordFailure(DateTimeOffset now)
    {
        Failures++;
        if (Failures >= FailuresBeforeBlock)
        {
            BlockedUntil = now + _blocks[Math.Min(Failures - FailuresBeforeBlock, _blocks.Length - 1)];
        }
    }

    public void RecordSuccess()
    {
        Failures = 0;
        BlockedUntil = null;
    }
}

/// <summary>Code de secours, effacé dès qu'il sert. Seule son empreinte est stockée.</summary>
public sealed class RecoveryCode : StationEntity
{
    public required Guid UserId { get; init; }

    public required byte[] CodeHash { get; init; }
}

/// <summary>
/// Navigateur dispensé de code à la connexion, jamais pour une action sensible. Effacé à la révocation.
/// </summary>
public sealed class TrustedDevice : StationEntity
{
    public required Guid UserId { get; init; }

    public required byte[] TokenHash { get; init; }

    public required string Name { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }
}
