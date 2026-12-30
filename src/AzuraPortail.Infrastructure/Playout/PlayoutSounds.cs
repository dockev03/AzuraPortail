using System.Globalization;
using System.Security.Cryptography;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Playout;

/// <summary>Met une version d'un son dans AzuraCast, une seule fois, et la décrit pour le plan.</summary>
public sealed class PlayoutSounds(
    PortalDbContext db,
    AudioStorage storage,
    IAzuraCastClient azuraCast,
    TimeProvider timeProvider)
{
    /// <param name="name">
    /// Nom à l'antenne à la place de celui du son. Plusieurs sons peuvent le partager : un repère propre au fichier les
    /// distingue.
    /// </param>
    public async Task<PlayoutSound> SendAsync(
        AudioVersion version, AudioAsset sound, string artist, CancellationToken cancellationToken, string? name = null)
    {
        var title = await TitleAsync(version, sound, name, cancellationToken);
        if (version.AzuracastMediaId is null)
        {
            await using var file = File.OpenRead(storage.SourcePath(version));
            // Seul part à l'antenne le fichier qui a été analysé. Empreinte lue sur le flux envoyé ensuite.
            if (Convert.ToHexStringLower(await SHA256.HashDataAsync(file, cancellationToken)) != version.Sha256)
            {
                throw new IOException($"Le fichier du son {version.Id} a changé depuis son analyse.");
            }

            file.Position = 0;
            var media = await azuraCast.UploadAsync(
                PortalPaths.Root, $"{version.Id:N}.{Extension(version)}", file, cancellationToken);

            // Un titre propre à chaque son : deux titres identiques de suite ne seraient pas prouvés.
            await azuraCast.SetTagsAsync(media.Id, title, artist, cancellationToken);
            version.AzuracastMediaId = media.UniqueId;
            await db.SaveChangesAsync(cancellationToken);
        }

        return new(version.AzuracastMediaId, title, artist,
            TimeSpan.FromMilliseconds(version.DurationMs!.Value), version.Id);
    }

    private async Task<string> TitleAsync(
        AudioVersion version, AudioAsset sound, string? name, CancellationToken cancellationToken)
    {
        if (name is not null)
        {
            return $"{name} · {version.Id.ToString("N")[^6..]}";
        }

        var timeZone = await db.Stations.Where(s => s.Id == sound.StationId).Select(s => s.TimeZone)
            .SingleAsync(cancellationToken);
        var local = StationClock.TryCreate(timeZone, timeProvider)!.ToLocal(sound.CreatedAt);
        return string.Create(CultureInfo.InvariantCulture, $"{sound.Title} ({local:dd/MM HH:mm})");
    }

    private static string Extension(AudioVersion version) => version.Format switch
    {
        "mp3" or "wav" or "flac" or "aac" or "ogg" => version.Format,
        _ => throw new InvalidOperationException($"Format de son inattendu : {version.Format}."),
    };
}
