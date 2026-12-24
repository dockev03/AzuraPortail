namespace AzuraPortail.Core.Rundowns;

public static class RundownLineType
{
    public const string Sound = "sound";
    public const string Mic = "mic";
    public const string Title = "title";
    public const string AdBreak = "ad_break";
    public const string Note = "note";

    /// <summary>Types qu'une personne ajoute. Les écrans publicitaires sont insérés d'office.</summary>
    public static bool CanBeAdded(string? type) => type is Sound or Mic or Title or Note;
}

/// <summary>Conducteur d'une émission à une date (GRI-04), attaché à un bloc de la grille publiée.</summary>
public sealed class Rundown : StationEntity
{
    public required Guid ShowId { get; init; }

    /// <summary>Date locale où commence le bloc.</summary>
    public required DateOnly Date { get; init; }

    /// <summary>Clé du créneau, ou de l'exception qui l'ajoute.</summary>
    public required Guid BlockKey { get; set; }

    /// <summary>Dernier horaire connu du bloc : sert encore si le créneau disparaît de la grille.</summary>
    public required TimeOnly Time { get; set; }

    public required int DurationMinutes { get; set; }

    public List<RundownItem> Items { get; } = [];
}

/// <summary>Une ligne du conducteur.</summary>
public sealed class RundownItem : StationEntity
{
    public Guid RundownId { get; init; }

    public required int Position { get; set; }

    public required string Type { get; init; }

    public required string Label { get; set; }

    public string? Artist { get; set; }

    public int DurationSeconds { get; set; }

    /// <summary>Heure locale imposée. Nulle : la ligne suit la précédente.</summary>
    public TimeOnly? FixedTime { get; set; }

    public bool ToCut { get; set; }

    public Guid? AudioAssetId { get; set; }

    /// <summary>Écran publicitaire du plan de diffusion.</summary>
    public Guid? PlayoutItemId { get; init; }

    /// <summary>Écran placé par une personne. Sinon il se replace seul à son heure.</summary>
    public bool Pinned { get; set; }

    /// <summary>Augmente à chaque modification : on n'écrase pas une version qu'on n'a pas vue.</summary>
    public int Version { get; set; } = 1;

    public Guid? LockedById { get; set; }

    public DateTimeOffset? LockedUntil { get; set; }

    public bool IsLockedFor(Guid userId, DateTimeOffset now) =>
        LockedById is { } holder && holder != userId && LockedUntil > now;
}
