using AzuraPortail.Core.Audio;
using Microsoft.Extensions.Options;

namespace AzuraPortail.Infrastructure.Audio;

public sealed class AudioOptions
{
    public const string Section = "Audio";

    /// <summary>Volume « audio », partagé par l'API et le worker, hors de la racine web.</summary>
    public string Path { get; set; } = "/data/audio";

    public string FFmpeg { get; set; } = "ffmpeg";

    public string FFprobe { get; set; } = "ffprobe";
}

/// <summary>Occupation du disque qui porte les sons.</summary>
public readonly record struct DiskSpace(long Total, long Free);

/// <summary>Fichiers nommés par UUID : aucun nom envoyé ne touche le disque.</summary>
public class AudioStorage(IOptions<AudioOptions> options)
{
    public string OriginalPath(Guid fileId) => PathOf("originals", fileId.ToString("N"));

    /// <summary>Fichier fabriqué par le portail, à côté des originaux et jamais à leur place.</summary>
    public string CorrectedPath(Guid fileId) => PathOf("corrected", fileId.ToString("N") + ".flac");

    public string SourcePath(AudioVersion version) =>
        version.Origin is AudioOrigin.Correction or AudioOrigin.Edit
            ? CorrectedPath(version.FileId)
            : OriginalPath(version.FileId);

    public string PreviewPath(Guid fileId) => PathOf("previews", fileId.ToString("N") + ".mp3");

    /// <summary>Forme d'onde fine de l'original, pour la découpe. Se refait depuis l'original.</summary>
    public string PeaksPath(Guid fileId) => PathOf("peaks", fileId.ToString("N"));

    /// <summary>Écrit à côté puis renommé : l'API ne lit jamais un fichier à moitié.</summary>
    public Task WritePeaksAsync(Guid fileId, byte[] peaks, CancellationToken cancellationToken) =>
        WriteAsync(PeaksPath(fileId), peaks, cancellationToken);

    internal static async Task WriteAsync(string path, byte[] content, CancellationToken cancellationToken)
    {
        await File.WriteAllBytesAsync(path + ".part", content, cancellationToken);
        File.Move(path + ".part", path, overwrite: true);
    }

    /// <summary>Copie de travail d'un titre d'AzuraCast (MUS-06). La durée change si le fichier est remplacé.</summary>
    public string LibraryPath(Guid trackId, int lengthMs, string extension) =>
        PathOf("library", FormattableString.Invariant($"{trackId:N}-{lengthMs}{extension}"));

    /// <summary>Se refont à la demande : rien n'est perdu.</summary>
    public void PurgeLibrary(DateTimeOffset before)
    {
        var folder = Path.Combine(Root(), "library");
        foreach (var file in Directory.Exists(folder) ? Directory.GetFiles(folder) : [])
        {
            if (File.GetLastWriteTimeUtc(file) < before.UtcDateTime)
            {
                File.Delete(file);
            }
        }
    }

    public void Delete(Guid fileId)
    {
        File.Delete(PeaksPath(fileId));
        File.Delete(OriginalPath(fileId));
        File.Delete(PreviewPath(fileId));
    }

    public void DeleteCorrected(Guid fileId)
    {
        File.Delete(CorrectedPath(fileId));
        File.Delete(PreviewPath(fileId));
    }

    /// <summary>Brouillon de montage écarté : envoyé ou fabriqué, ses fichiers partent.</summary>
    public void DeleteDraft(Guid fileId)
    {
        Delete(fileId);
        DeleteCorrected(fileId);
    }

    public virtual DiskSpace Space()
    {
        var drive = new DriveInfo(Root());
        return new(drive.TotalSize, drive.AvailableFreeSpace);
    }

    private string PathOf(string folder, string name)
    {
        var directory = Path.Combine(Root(), folder);
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, name);
    }

    private string Root()
    {
        var root = Path.GetFullPath(options.Value.Path);
        Directory.CreateDirectory(root);
        return root;
    }
}
