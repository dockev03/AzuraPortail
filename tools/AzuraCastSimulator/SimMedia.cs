using AzuraPortail.Infrastructure.AzuraCast;

namespace AzuraCastSimulator;

/// <summary>Son de la bibliothèque simulée. Aucun contenu audio n'est conservé.</summary>
public sealed record SimMedia(int Id, string UniqueId, string Path, double Length, string Title, string Artist)
{
    public string Album { get; init; } = "";

    public string Genre { get; init; } = "";

    public string? Isrc { get; init; }

    public long Size => (long)(Length * 16_000);

    /// <summary>Champs personnalisés d'AzuraCast, par nom court. Nul : aucun.</summary>
    public IReadOnlyDictionary<string, string?>? CustomFields { get; init; }

    /// <summary><c>extra_metadata</c>.</summary>
    public AzuraCastCues Cues { get; init; } = new();

    /// <summary>Secondes à l'antenne : de l'entrée au départ du titre suivant (constaté sur la 0.24.3).</summary>
    public double AiredSeconds => Cues.ToPoints().AiredMs((int)Math.Round(Length * 1000)) / 1000.0;

    /// <summary>Playlists ajoutées une à une.</summary>
    public IReadOnlyList<int> Playlists { get; init; } = [];

    /// <summary>Playlists tenues d'un dossier : une écriture sur le fichier ne les retire pas.</summary>
    public IReadOnlyList<int> FolderPlaylists { get; init; } = [];
}

/// <summary>Playlist de la bibliothèque simulée.</summary>
public sealed record SimPlaylist(int Id, string Name)
{
    public string Source { get; init; } = "songs";

    public string Type { get; init; } = "default";

    public int Weight { get; init; } = 3;

    public bool IsEnabled { get; init; } = true;

    public bool IsJingle { get; init; }
}
