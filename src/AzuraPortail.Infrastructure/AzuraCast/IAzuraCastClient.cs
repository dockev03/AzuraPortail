namespace AzuraPortail.Infrastructure.AzuraCast;

/// <summary>API publique d'AzuraCast, limitée à ce que le portail utilise.</summary>
public interface IAzuraCastClient
{
    Task<NowPlaying> GetNowPlayingAsync(CancellationToken cancellationToken);

    /// <summary>
    /// La clé ouvre-t-elle l'administration d'AzuraCast ? Le compte du portail doit être limité à la station.
    /// </summary>
    Task<bool> HasAdminAccessAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<AzuraCastMedia>> GetFilesAsync(CancellationToken cancellationToken);

    Task<AzuraCastMedia> GetFileAsync(int id, CancellationToken cancellationToken);

    /// <summary>Titre et artiste d'un son envoyé par le portail.</summary>
    Task SetTagsAsync(int id, string title, string artist, CancellationToken cancellationToken);

    /// <summary>
    /// Tags demandés par le programmateur musical, réécrits par AzuraCast dans le fichier. Seuls ceux fournis
    /// sont envoyés : <c>title</c>, <c>artist</c>, <c>album</c>, <c>genre</c>, <c>isrc</c>.
    /// </summary>
    Task UpdateTagsAsync(int id, IReadOnlyDictionary<string, string> tags, CancellationToken cancellationToken);

    /// <summary>
    /// Écriture partielle de <c>extra_metadata</c> : un champ absent reste, un champ nul est effacé. AzuraCast ne
    /// contrôle rien et répond toujours « success » : relire après.
    /// </summary>
    Task UpdateCuesAsync(int id, IReadOnlyDictionary<string, double?> cues, CancellationToken cancellationToken);

    /// <summary>Copie le fichier d'un titre dans <paramref name="target"/>. Faux : plus gros que la limite.</summary>
    Task<bool> DownloadAsync(int id, Stream target, long maxBytes, CancellationToken cancellationToken);

    Task<IReadOnlyList<AzuraCastPlaylist>> GetPlaylistsAsync(CancellationToken cancellationToken);

    Task<AzuraCastPlaylist> CreatePlaylistAsync(string name, int weight, CancellationToken cancellationToken);

    /// <summary>Écriture partielle : <c>name</c>, <c>weight</c>, <c>is_enabled</c>.</summary>
    Task UpdatePlaylistAsync(
        int id, IReadOnlyDictionary<string, object> changes, CancellationToken cancellationToken);

    /// <summary>
    /// Remplace les playlists ajoutées une à une à un fichier. Un identifiant inconnu est ignoré sans erreur
    /// par AzuraCast : la liste complète doit venir d'une lecture récente.
    /// </summary>
    Task SetFilePlaylistsAsync(int id, IReadOnlyList<int> playlists, CancellationToken cancellationToken);

    Task<IReadOnlyList<AzuraCastEntry>> ListDirectoryAsync(string directory, CancellationToken cancellationToken);

    /// <summary>Crée <paramref name="name"/> dans <paramref name="parent"/> (vide : la racine).</summary>
    Task CreateDirectoryAsync(string parent, string name, CancellationToken cancellationToken);

    /// <summary>Envoie un son sous <c>portail/</c> par morceaux et rend le média créé.</summary>
    Task<AzuraCastMedia> UploadAsync(
        string directory,
        string fileName,
        Stream content,
        CancellationToken cancellationToken);
}
