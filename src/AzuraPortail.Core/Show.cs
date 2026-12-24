namespace AzuraPortail.Core;

public static class ShowKind
{
    /// <summary>Émission.</summary>
    public const string Program = "program";

    /// <summary>Chronique : flash info, météo... Une émission courte.</summary>
    public const string Segment = "segment";
}

/// <summary>Une émission ou une chronique. Sert de portée aux droits.</summary>
public sealed class Show : StationEntity
{
    public required string Name { get; set; }

    public string Kind { get; set; } = ShowKind.Program;

    /// <summary>Inactive : gardée avec son historique, mais plus aucun dépôt.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>Durée attendue d'un son. Un écart est signalé, jamais refusé.</summary>
    public int? ExpectedSeconds { get; set; }

    /// <summary>Durée de validité donnée aux sons déposés. Nulle : ils ne périment pas.</summary>
    public int? ValidityHours { get; set; }

    public string? Description { get; set; }

    /// <summary>Validation directe ou par un responsable (<see cref="Segments.ReviewMode"/>).</summary>
    public string ReviewMode { get; set; } = Segments.ReviewMode.Review;
}

/// <summary>Image d'une émission, réencodée par le serveur. Remplacée ou effacée pour de bon.</summary>
public sealed class ShowImage : StationEntity
{
    public required Guid ShowId { get; init; }

    public required string ContentType { get; set; }

    public required byte[] Data { get; set; }

    /// <summary>SHA-256 en hexadécimal : change avec l'image, sert d'adresse et d'ETag.</summary>
    public required string Hash { get; set; }
}
