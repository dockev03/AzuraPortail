namespace AzuraPortail.Core.Devices;

public enum DeviceKind
{
    AntennaLive,
    Encoder,
}

/// <summary>
/// Appareil du studio (STU-01). En attente tant que son code n'a pas servi, puis associé avec un jeton.
/// La base ne garde que les empreintes.
/// </summary>
public sealed class Device : StationEntity
{
    public required string Name { get; set; }

    public required DeviceKind Kind { get; init; }

    public byte[]? CodeHash { get; set; }

    public DateTimeOffset? CodeExpiresAt { get; set; }

    public byte[]? TokenHash { get; set; }

    public DateTimeOffset? PairedAt { get; set; }

    public DateTimeOffset? LastSeenAt { get; set; }

    /// <summary>Version annoncée par l'appareil à l'association.</summary>
    public string? Version { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }
}
