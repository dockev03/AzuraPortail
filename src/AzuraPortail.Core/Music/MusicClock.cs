namespace AzuraPortail.Core.Music;

/// <summary>Heure type (MUS-04) : suite d'emplacements, reprise du début quand l'heure n'est pas remplie.</summary>
public sealed class MusicClock : StationEntity
{
    public const int MaxNameLength = 80;
    public const int MaxSlots = 60;

    public required string Name { get; set; }

    public List<MusicClockSlot> Slots { get; } = [];
}

public sealed class MusicClockSlot : Entity
{
    public Guid ClockId { get; init; }

    /// <summary>Ordre dans l'heure, à partir de 0.</summary>
    public required int Position { get; init; }

    /// <summary>Catégorie où choisir le titre. Nulle si elle a été supprimée : l'emplacement est sauté.</summary>
    public Guid? CategoryId { get; init; }
}

/// <summary>Écarts de la station (MUS-03), de début à début, en minutes. Sans ligne : valeurs livrées.</summary>
public sealed class RotationRule : StationEntity
{
    public const int DefaultTitleMinutes = 240;
    public const int DefaultArtistMinutes = 60;
    public const int DefaultAlbumMinutes = 60;

    /// <summary>72 h, comme dans AntennaLive.</summary>
    public const int MaxTitleMinutes = 72 * 60;

    public const int MaxOtherMinutes = 24 * 60;

    public int TitleMinutes { get; set; } = DefaultTitleMinutes;

    public int ArtistMinutes { get; set; } = DefaultArtistMinutes;

    public int AlbumMinutes { get; set; } = DefaultAlbumMinutes;

    public static bool IsValid(int title, int artist, int album) =>
        title is >= 0 and <= MaxTitleMinutes
        && artist is >= 0 and <= MaxOtherMinutes
        && album is >= 0 and <= MaxOtherMinutes;

    public SeparationRules ToRules() => new(
        TimeSpan.FromMinutes(TitleMinutes), TimeSpan.FromMinutes(ArtistMinutes), TimeSpan.FromMinutes(AlbumMinutes));
}

/// <summary>Tranche où un titre ne doit pas passer, en heure de la station. Jamais assouplie.</summary>
public sealed class TrackForbiddenWindow : StationEntity
{
    public const int MaxPerTrack = 10;

    public required Guid TrackId { get; init; }

    /// <summary>Un bit par jour, lundi en premier.</summary>
    public required int Days { get; init; }

    public required TimeOnly Start { get; init; }

    /// <summary>Exclue. Avant le début : le lendemain. Égale au début : toute la journée.</summary>
    public required TimeOnly End { get; init; }

    public QuotaWindow Window => new(Days, Start, End);
}

/// <summary>Heure générée : une heure de la station, ou la partie qu'un créneau « musique » en occupe.</summary>
public sealed class ClockHour : StationEntity
{
    public required DateTimeOffset StartsAt { get; init; }

    public required DateTimeOffset EndsAt { get; init; }

    public required Guid ClockId { get; set; }

    /// <summary>Réglages utilisés. Différents des réglages actuels : l'heure est à refaire.</summary>
    public required string Fingerprint { get; set; }

    /// <summary>Durée des écrans et chroniques comptés dans l'heure, en secondes.</summary>
    public int InterruptionSeconds { get; set; }

    public List<ClockPick> Picks { get; } = [];
}

/// <summary>Titre choisi pour un emplacement, et pourquoi. Sans titre : l'emplacement est sauté.</summary>
public sealed class ClockPick : Entity
{
    public Guid HourId { get; init; }

    /// <summary>Ordre de passage dans l'heure, à partir de 0.</summary>
    public required int Position { get; init; }

    public Guid? CategoryId { get; set; }

    public Guid? TrackId { get; set; }

    public string? MediaRef { get; set; }

    /// <summary>Estimation : l'heure réelle dépend des titres et des écrans qui précèdent.</summary>
    public DateTimeOffset EstimatedAt { get; set; }

    /// <summary>En plus de l'heure, au cas où elle serait plus courte que prévu.</summary>
    public bool Reserve { get; set; }

    /// <summary>Règle levée, voir <see cref="Relaxation"/>.</summary>
    public string Relaxed { get; set; } = Relaxation.None;

    /// <summary>Raison d'un emplacement vide, voir <see cref="ClockGap"/>.</summary>
    public string? Gap { get; set; }

    /// <summary>Dernier passage connu avant celui-ci. Nul : jamais passé dans la période regardée.</summary>
    public DateTimeOffset? LastPlayedAt { get; set; }

    /// <summary>Titres de la catégorie, et parmi eux ceux qui respectaient toutes les règles.</summary>
    public int Candidates { get; set; }

    public int Eligible { get; set; }

    /// <summary>Choisi à la main : la génération n'y touche plus.</summary>
    public bool Pinned { get; set; }

    /// <summary>Le titre choisi à la main n'est plus possible, il a été remplacé.</summary>
    public bool PinLost { get; set; }

    public Guid? PlayoutItemId { get; set; }
}

/// <summary>Règle levée pour remplir un emplacement, de la moins à la plus gênante. Chacune lève les précédentes.</summary>
public static class Relaxation
{
    public const string None = "none";
    public const string Album = "album";
    public const string Artist = "artist";
    public const string Title = "title";
}

public static class ClockGap
{
    public const string NoCategory = "no_category";
    public const string NoTrack = "no_track";

    /// <summary>Tous les titres sont dans une tranche interdite, ou identiques au titre voisin.</summary>
    public const string Forbidden = "forbidden";
}
