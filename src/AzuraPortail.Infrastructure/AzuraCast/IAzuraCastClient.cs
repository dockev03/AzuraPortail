namespace AzuraPortail.Infrastructure.AzuraCast;

/// <summary>API publique d'AzuraCast, limitée à ce que le portail utilise.</summary>
public interface IAzuraCastClient
{
    Task<NowPlaying> GetNowPlayingAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<AzuraCastMedia>> GetFilesAsync(CancellationToken cancellationToken);

    Task<AzuraCastMedia> GetFileAsync(int id, CancellationToken cancellationToken);

    /// <summary>Titre et artiste d'un son envoyé par le portail.</summary>
    Task SetTagsAsync(int id, string title, string artist, CancellationToken cancellationToken);

    /// <summary>
    /// Tags demandés par le programmateur musical, réécrits par AzuraCast dans le fichier. Seuls ceux fournis
    /// sont envoyés : <c>title</c>, <c>artist</c>, <c>album</c>, <c>genre</c>, <c>isrc</c>.
    /// </summary>
    Task UpdateTagsAsync(int id, IReadOnlyDictionary<string, string> tags, CancellationToken cancellationToken);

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
