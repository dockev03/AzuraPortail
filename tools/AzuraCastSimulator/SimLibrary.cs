using System.Globalization;
using AzuraPortail.Infrastructure.AzuraCast;

namespace AzuraCastSimulator;

/// <summary>Bibliothèque en mémoire. Les accès sont protégés par <see cref="SimStation"/>.</summary>
public sealed class SimLibrary
{
    private const double UploadedLength = 30;

    private readonly List<SimMedia> _media = [];
    private readonly SortedSet<string> _directories = new(StringComparer.Ordinal);
    private int _lastId;

    public SimLibrary()
    {
        // Titres de l'AutoDJ, hors de « portail/ ».
        double[] lengths = [215, 188, 240, 202];
        for (var i = 0; i < lengths.Length; i++)
        {
            Add($"musique/titre-{i + 1}.mp3", lengths[i]);
        }

        _directories.Add("musique");
    }

    public IReadOnlyList<SimMedia> All => _media;

    /// <summary>Comme sur une station neuve : une seule playlist, « default ».</summary>
    public List<SimPlaylist> Playlists { get; } = [new(1, "default")];

    private int _lastPlaylistId = 1;

    /// <summary>Ni noms uniques ni poids bornés, comme l'API 0.24.3.</summary>
    public SimPlaylist AddPlaylist(string name, int weight = 3, string source = "songs")
    {
        var added = new SimPlaylist(++_lastPlaylistId, name) { Weight = weight < 1 ? 3 : weight, Source = source };
        Playlists.Add(added);
        return added;
    }

    public bool ChangePlaylist(int id, Func<SimPlaylist, SimPlaylist> change)
    {
        var index = Playlists.FindIndex(p => p.Id == id);
        if (index >= 0)
        {
            Playlists[index] = change(Playlists[index]);
        }

        return index >= 0;
    }

    public bool RemovePlaylist(int id)
    {
        for (var i = 0; i < _media.Count; i++)
        {
            _media[i] = _media[i] with
            {
                Playlists = [.. _media[i].Playlists.Where(p => p != id)],
                FolderPlaylists = [.. _media[i].FolderPlaylists.Where(p => p != id)],
            };
        }

        return Playlists.RemoveAll(p => p.Id == id) > 0;
    }

    /// <summary>
    /// Remplace les playlists directes. Un identifiant inconnu est ignoré avec « success » : les autres sont
    /// alors retirés (vérifié sur la 0.24.3).
    /// </summary>
    public bool SetPlaylists(int mediaId, IEnumerable<int> playlists) => Change(
        media => media.Id == mediaId,
        media => media with
        {
            Playlists =
            [
                .. playlists.Distinct().Where(id => Playlists.Exists(p => p.Id == id)
                    && !media.FolderPlaylists.Contains(id)),
            ],
        });

    public IReadOnlyList<SimMedia> Rotation =>
        [.. _media.Where(media => media.Path.StartsWith("musique/", StringComparison.Ordinal))];

    public SimMedia? Find(string uniqueId) => _media.Find(media => media.UniqueId == uniqueId);

    public SimMedia Add(string path, double length = UploadedLength)
    {
        var index = _media.FindIndex(media => media.Path == path);
        if (index >= 0)
        {
            return _media[index] = _media[index] with { Length = length };
        }

        var id = ++_lastId;
        var added = new SimMedia(
            id,
            id.ToString("x24", CultureInfo.InvariantCulture),
            path,
            length,
            System.IO.Path.GetFileNameWithoutExtension(path),
            "Simulateur");
        _media.Add(added);
        return added;
    }

    /// <summary>Écriture partielle, comme AzuraCast : un champ absent reste.</summary>
    public bool SetTags(int id, string? title, string? artist, string? album, string? genre, string? isrc) =>
        Change(media => media.Id == id, media => media with
        {
            Title = title ?? media.Title,
            Artist = artist ?? media.Artist,
            Album = album ?? media.Album,
            Genre = genre ?? media.Genre,
            Isrc = isrc ?? media.Isrc,
        });

    /// <summary>
    /// Écriture partielle de <c>extra_metadata</c> : un champ absent reste, un champ nul ou négatif est effacé, une
    /// clé inconnue est ignorée. Rien d'autre n'est contrôlé (vérifié sur la 0.24.3).
    /// </summary>
    public bool SetCues(int id, IReadOnlyDictionary<string, double?> sent)
    {
        return Change(media => media.Id == id, media => media with
        {
            Cues = new AzuraCastCues(
                sent.TryGetValue("amplify", out var gain) ? gain : media.Cues.Amplify,
                Field("cue_in", media.Cues.CueIn),
                Field("cue_out", media.Cues.CueOut),
                Field("fade_in", media.Cues.FadeIn),
                Field("fade_out", media.Cues.FadeOut),
                Field("cross_start_next", media.Cues.CrossStartNext)),
        });

        double? Field(string name, double? current) =>
            sent.TryGetValue(name, out var value) ? value is < 0 ? null : value : current;
    }

    public bool Change(Predicate<SimMedia> which, Func<SimMedia, SimMedia> change)
    {
        var index = _media.FindIndex(which);
        if (index >= 0)
        {
            _media[index] = change(_media[index]);
        }

        return index >= 0;
    }

    public bool Remove(string path) => _media.RemoveAll(media => media.Path == path) > 0;

    /// <summary>
    /// Déplacement sur le disque : AzuraCast y voit une suppression et un nouveau fichier, avec un nouvel
    /// identifiant (vérifié sur la 0.24.3).
    /// </summary>
    public bool Move(string from, string to)
    {
        if (_media.Find(media => media.Path == from) is not { } old)
        {
            return false;
        }

        Remove(from);
        var moved = Add(to, old.Length);
        return Change(media => media.Id == moved.Id, media => old with
        {
            Id = media.Id,
            UniqueId = media.UniqueId,
            Path = to,
        });
    }

    public void CreateDirectory(string path) => _directories.Add(path.Trim('/'));

    /// <summary>Contenu direct d'un dossier : sous-dossiers puis sons.</summary>
    public IEnumerable<(string Path, SimMedia? Media)> List(string directory)
    {
        var parent = directory.Trim('/');
        return _directories.Where(path => Parent(path) == parent).Select(path => (path, (SimMedia?)null))
            .Concat(_media.Where(media => Parent(media.Path) == parent).Select(media => (media.Path, (SimMedia?)media)));
    }

    private static string Parent(string path)
    {
        var slash = path.LastIndexOf('/');
        return slash < 0 ? "" : path[..slash];
    }
}
