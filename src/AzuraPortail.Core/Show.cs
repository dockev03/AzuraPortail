namespace AzuraPortail.Core;

/// <summary>Une émission. Sert de portée aux droits.</summary>
public sealed class Show : StationEntity
{
    public required string Name { get; set; }

    /// <summary>Couleur au format #RRGGBB, choisie par la station.</summary>
    public string? Color { get; set; }
}
