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
        version.Origin == AudioOrigin.Correction ? CorrectedPath(version.FileId) : OriginalPath(version.FileId);

    public string PreviewPath(Guid fileId) => PathOf("previews", fileId.ToString("N") + ".mp3");

    public void Delete(Guid fileId)
    {
        File.Delete(OriginalPath(fileId));
        File.Delete(PreviewPath(fileId));
    }

    public void DeleteCorrected(Guid fileId)
    {
        File.Delete(CorrectedPath(fileId));
        File.Delete(PreviewPath(fileId));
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
