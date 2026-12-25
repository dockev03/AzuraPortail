using System.Globalization;
using AzuraPortail.Core.Archive;
using AzuraPortail.Infrastructure.Audio;
using Microsoft.Extensions.Options;

namespace AzuraPortail.Infrastructure.Archive;

public sealed class ArchiveOptions
{
    public const string Section = "Archive";

    /// <summary>Volume « archive » : écrit par le worker, seulement lu par l'API.</summary>
    public string Path { get; set; } = "/data/archive";

    /// <summary>Adresse du flux MP3. Vide : celle que donne AzuraCast (<c>listen_url</c>).</summary>
    public string? StreamUrl { get; set; }

    /// <summary>En dessous, l'archive s'arrête : l'antenne et la base passent avant elle.</summary>
    public long MinFreeBytes { get; set; } = 2L * 1024 * 1024 * 1024;

    /// <summary>Attente avant de dater un fichier : Icecast envoie d'abord plusieurs secondes d'avance.</summary>
    public TimeSpan Settle { get; set; } = TimeSpan.FromSeconds(5);
}

/// <summary>Fichiers nommés par leur début en UTC, à la milliseconde : aucun changement d'heure ne les écrase.</summary>
public class ArchiveStorage(IOptions<ArchiveOptions> options)
{
    private const string NameFormat = "yyyyMMdd'T'HHmmssfff'Z'";
    private const string Extension = ".mp3";

    public string PathOf(DateTimeOffset start) => Path.Combine(
        Root(), start.UtcDateTime.ToString(NameFormat, CultureInfo.InvariantCulture) + Extension);

    /// <summary>Débuts des fichiers présents, du plus ancien au plus récent.</summary>
    public IReadOnlyList<DateTimeOffset> Starts() =>
    [
        .. Directory.EnumerateFiles(Root(), "*" + Extension)
            .Select(path => DateTimeOffset.TryParseExact(
                Path.GetFileNameWithoutExtension(path), NameFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var start)
                ? start
                : (DateTimeOffset?)null)
            .OfType<DateTimeOffset>()
            .Order(),
    ];

    public virtual DiskSpace Space()
    {
        var drive = new DriveInfo(Root());
        return new(drive.TotalSize, drive.AvailableFreeSpace);
    }

    /// <summary>Verrou tenu tant que le fichier reste ouvert : un seul enregistreur, même sans base.</summary>
    public FileStream? TryLock()
    {
        try
        {
            return new(Path.Combine(Root(), "recorder.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            return null;
        }
    }

    private string Root()
    {
        var root = Path.GetFullPath(options.Value.Path);
        Directory.CreateDirectory(root);
        return root;
    }
}
