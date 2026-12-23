namespace AzuraPortail.Core.Notifications;

/// <summary>Une notification affichée dans le portail, envoyée aussi par e-mail.</summary>
public sealed class Notification : StationEntity
{
    public required Guid UserId { get; init; }

    public required string Type { get; init; }

    /// <summary>JSON : les valeurs à placer dans le texte.</summary>
    public required string Data { get; init; }

    public DateTimeOffset? ReadAt { get; set; }

    /// <summary>Nul : attend le résumé quotidien.</summary>
    public DateTimeOffset? MailQueuedAt { get; set; }
}

/// <summary>Navigateur déjà vu pour une personne. Seule l'empreinte de son jeton est stockée.</summary>
public sealed class KnownDevice : StationEntity
{
    public required Guid UserId { get; init; }

    public required byte[] TokenHash { get; init; }

    public DateTimeOffset LastSeenAt { get; set; }
}
