namespace AzuraPortail.Core.Billing;

/// <summary>Clé de lecture pour l'outil de facturation (PUB-10). La base ne garde que son empreinte.</summary>
public sealed class ApiKey : StationEntity
{
    public required string Name { get; set; }

    public byte[]? TokenHash { get; set; }

    public DateTimeOffset? LastUsedAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }
}
