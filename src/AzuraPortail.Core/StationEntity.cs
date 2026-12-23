namespace AzuraPortail.Core;

/// <summary>Entité rattachée à la station (ADR-9).</summary>
public abstract class StationEntity : Entity
{
    public required Guid StationId { get; init; }
}
