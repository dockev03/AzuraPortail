namespace AzuraPortail.Core.Music;

/// <summary>Une plage de programmation d'AzuraCast, en heure de la station. Heures au format HHMM.</summary>
/// <param name="Days">1 (lundi) à 7 (dimanche). Vide : tous les jours.</param>
public sealed record PlaylistSchedule(
    int StartTime,
    int EndTime,
    IReadOnlyList<int> Days,
    DateOnly? StartDate = null,
    DateOnly? EndDate = null,
    bool LoopOnce = false);

/// <summary>
/// Copie d'une playlist d'AzuraCast, qui fait foi (ADR-56). Le portail ne la modifie que si elle lui est
/// rattachée.
/// </summary>
public sealed class Playlist : StationEntity
{
    public const int MaxNameLength = 200;

    public const int MinWeight = 1;

    /// <summary>Borne de l'écran d'AzuraCast. Son API n'en vérifie aucune.</summary>
    public const int MaxWeight = 25;

    /// <summary>Playlist de titres : la seule qu'on peut alimenter.</summary>
    public const string SongsSource = "songs";

    /// <summary>Rotation générale, au poids. Les autres types jouent « toutes les X ».</summary>
    public const string StandardType = "default";

    public required int AzuraCastId { get; init; }

    public required string Name { get; set; }

    public string Type { get; set; } = StandardType;

    public string Source { get; set; } = SongsSource;

    public int Weight { get; set; }

    public bool Enabled { get; set; }

    public bool Jingle { get; set; }

    /// <summary>Interruption, piste unique, bloc : hors de la rotation ordinaire.</summary>
    public List<string> Options { get; set; } = [];

    public List<PlaylistSchedule> Schedule { get; set; } = [];

    // Propres au portail.

    /// <summary>Rattachée : le portail peut la modifier.</summary>
    public bool Attached { get; set; }

    /// <summary>Catégorie qui dicte son contenu. Demande le rattachement.</summary>
    public Guid? CategoryId { get; set; }

    /// <summary>Motif de la dernière alimentation en échec, nul si tout est à jour.</summary>
    public string? FeedError { get; set; }

    public DateTimeOffset? FedAt { get; set; }

    public bool CanBeFed => Source == SongsSource;
}
