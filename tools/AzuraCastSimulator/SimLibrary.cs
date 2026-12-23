using System.Globalization;

namespace AzuraCastSimulator;

/// <summary>Bibliothèque en mémoire. Les accès sont protégés par <see cref="SimStation"/>.</summary>
public sealed class SimLibrary
{
    private const double UploadedLength = 30;

    private readonly List<SimMedia> _media = [];
    private readonly SortedSet<string> _directories = new(StringComparer.Ordinal);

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

        var id = _media.Count + 1;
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

    public bool SetTags(int id, string title, string artist)
    {
        var index = _media.FindIndex(media => media.Id == id);
        if (index >= 0)
        {
            _media[index] = _media[index] with { Title = title, Artist = artist };
        }

        return index >= 0;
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
