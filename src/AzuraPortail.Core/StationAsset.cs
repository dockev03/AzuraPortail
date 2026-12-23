namespace AzuraPortail.Core;

public enum AssetKind
{
    LogoLight,
    LogoDark,

    /// <summary>Icône d'onglet choisie par l'admin.</summary>
    Icon,

    /// <summary>Icône d'onglet tirée du logo clair, utilisée sans icône choisie.</summary>
    IconAuto,
}

/// <summary>Image de la station, réencodée par le serveur. Remplacée ou effacée pour de bon.</summary>
public sealed class StationAsset : StationEntity
{
    public required AssetKind Kind { get; init; }

    public required string ContentType { get; set; }

    public required byte[] Data { get; set; }

    /// <summary>SHA-256 en hexadécimal : change avec l'image, sert d'adresse et d'ETag.</summary>
    public required string Hash { get; set; }
}
