namespace AzuraPortail.Core.Music;

/// <summary>Copie d'un titre de la bibliothèque d'AzuraCast, complétée par le portail (MUS-01).</summary>
public sealed class Track : StationEntity
{
    // Repris d'AzuraCast, qui fait foi.

    /// <summary>Numéro du fichier dans AzuraCast, pour l'écriture des tags.</summary>
    public required int AzuraCastId { get; set; }

    /// <summary>Identifiant unique AzuraCast en cours. Les anciens restent dans <see cref="TrackMedia"/>.</summary>
    public required string MediaRef { get; set; }

    public required string Path { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Artist { get; set; } = string.Empty;

    public string Album { get; set; } = string.Empty;

    public string Genre { get; set; } = string.Empty;

    public string Isrc { get; set; } = string.Empty;

    public int LengthMs { get; set; }

    public long Size { get; set; }

    // Points de repère (MUS-06), en millisecondes. Les cinq premiers viennent d'AzuraCast.

    public int? CueInMs { get; set; }

    public int? CueOutMs { get; set; }

    public int? FadeInMs { get; set; }

    public int? FadeOutMs { get; set; }

    public int? StartNextMs { get; set; }

    /// <summary>Conservé dans le portail, comme <see cref="OutroStartMs"/>.</summary>
    public int? IntroEndMs { get; set; }

    public int? OutroStartMs { get; set; }

    public CuePoints Cues
    {
        get => new(CueInMs, CueOutMs, FadeInMs, FadeOutMs, StartNextMs, IntroEndMs, OutroStartMs);
        set => (CueInMs, CueOutMs, FadeInMs, FadeOutMs, StartNextMs, IntroEndMs, OutroStartMs) = (
            value.CueInMs, value.CueOutMs, value.FadeInMs, value.FadeOutMs, value.StartNextMs, value.IntroEndMs,
            value.OutroStartMs);
    }

    /// <summary>Durée à l'antenne, repères compris : celle des horloges et de leurs preuves.</summary>
    public int AiredMs => Cues.AiredMs(LengthMs);

    // Propres au portail : la synchronisation ne les écrase jamais.

    public string? Label { get; set; }

    public string? Composer { get; set; }

    /// <summary>Code de langue, <see cref="MusicRules.Instrumental"/>, ou nul : inconnue.</summary>
    public string? Language { get; set; }

    public int? Bpm { get; set; }

    /// <summary>De 1 (calme) à 5 (très énergique).</summary>
    public int? Energy { get; set; }

    public Guid? CategoryId { get; set; }

    public List<string> Tags { get; set; } = [];

    /// <summary>Champs préremplissables saisis à la main : jamais repris d'AzuraCast ensuite.</summary>
    public List<string> EditedFields { get; set; } = [];

    /// <summary>Playlists AzuraCast du titre, ajoutées une à une.</summary>
    public List<int> PlaylistIds { get; set; } = [];

    /// <summary>Playlists qu'il tient d'un dossier : le portail ne peut pas les retirer.</summary>
    public List<int> FolderPlaylistIds { get; set; } = [];

    // Suivi.

    /// <summary>Absent au dernier passage : retiré si le suivant ne le voit toujours pas.</summary>
    public DateTimeOffset? MissingSince { get; set; }

    public DateTimeOffset? RetiredAt { get; set; }

    /// <summary>Titre, artiste et album sans accents ni ponctuation, pour la recherche.</summary>
    public string SearchText { get; set; } = string.Empty;
}

/// <summary>Identifiant AzuraCast qu'un titre a porté : relie ses passages au journal.</summary>
public sealed class TrackMedia : StationEntity
{
    public required Guid TrackId { get; set; }

    public required string MediaRef { get; init; }
}

public sealed class MusicCategory : StationEntity
{
    public const int MaxNameLength = 60;

    public required string Name { get; set; }

    /// <summary>Habillage, jingles : ses titres ne comptent pas dans la part francophone.</summary>
    public bool ExcludedFromQuota { get; set; }

    /// <summary>Écart titre propre à la catégorie, en minutes (MUS-03). Nul : celui de la station.</summary>
    public int? TitleRestMinutes { get; set; }
}

/// <summary>Résultat de la dernière synchronisation, montré sur la bibliothèque. Une ligne par station.</summary>
public sealed class LibraryState : StationEntity
{
    public DateTimeOffset? LastAttemptAt { get; set; }

    public DateTimeOffset? LastSuccessAt { get; set; }

    /// <summary>Code stable du dernier échec, nul si le dernier passage a réussi.</summary>
    public string? Error { get; set; }
}
