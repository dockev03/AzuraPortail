namespace AzuraPortail.Core.Audio;

/// <summary>Limites d'un dépôt (SECURITY.md). Aucun quota par personne (ADR-29).</summary>
public static class AudioRules
{
    public const long MaxSizeBytes = 500L * 1024 * 1024;

    public static readonly TimeSpan MaxDuration = TimeSpan.FromHours(3);

    /// <summary>Taille d'un morceau d'envoi, pas la limite d'un fichier.</summary>
    public const int ChunkBytes = 5 * 1024 * 1024;

    public const int MaxTitleLength = 200;

    public const int MaxFileNameLength = 255;

    /// <summary>Nombre de crêtes d'une forme d'onde.</summary>
    public const int PeakCount = 800;

    /// <summary>Crêtes par seconde de la forme d'onde fine, celle de la découpe (CHR-08).</summary>
    public const int FinePeaksPerSecond = 50;

    /// <summary>Un envoi sans nouveau morceau depuis ce délai est abandonné.</summary>
    public static readonly TimeSpan UploadExpiry = TimeSpan.FromHours(24);

    /// <summary>Place laissée libre sur le disque : un envoi qui l'entamerait est refusé.</summary>
    public const long ReservedDiskBytes = 1024L * 1024 * 1024;

    public const double DiskAlertRatio = 0.8;

    /// <summary>Titre proposé : le nom du fichier sans chemin ni extension.</summary>
    public static string TitleFrom(string fileName)
    {
        var name = fileName[(fileName.LastIndexOfAny(['/', '\\']) + 1)..];
        var dot = name.LastIndexOf('.');
        var title = new string([.. (dot > 0 ? name[..dot] : name).Where(c => !char.IsControl(c))]).Trim();
        return title.Length == 0 ? "son" : title.Length <= MaxTitleLength ? title : title[..MaxTitleLength];
    }

    /// <summary>Réduit des crêtes de fenêtres successives au nombre demandé, de 0 à 255.</summary>
    public static byte[] Downsample(IReadOnlyList<short> windowPeaks, int count = PeakCount)
    {
        var length = Math.Min(count, windowPeaks.Count);
        var peaks = new byte[length];
        for (var i = 0; i < length; i++)
        {
            var from = (int)((long)i * windowPeaks.Count / length);
            var to = (int)((long)(i + 1) * windowPeaks.Count / length);
            var max = 0;
            for (var j = from; j < to; j++)
            {
                max = Math.Max(max, windowPeaks[j]);
            }

            peaks[i] = (byte)(max * 255 / short.MaxValue);
        }

        return peaks;
    }
}
