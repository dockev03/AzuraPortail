namespace AzuraPortail.Core;

/// <summary>Base des entités : clé UUID v7, dates en UTC, suppression par corbeille.</summary>
public abstract class Entity
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }
}
