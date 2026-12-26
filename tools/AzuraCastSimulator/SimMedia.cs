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
