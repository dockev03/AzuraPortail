using System.Text.Json.Serialization;
using AzuraPortail.Core.Music;

namespace AzuraPortail.Infrastructure.AzuraCast;

// API native d'AzuraCast 0.24.3 : noms en snake_case, instants en secondes Unix.
// Seuls les champs utilisés par le portail sont repris.

public sealed record NowPlaying(
    NowPlayingListeners Listeners,
    NowPlayingLive Live,
    NowPlayingSong? NowPlayingTrack,
    bool IsOnline,
    NowPlayingStation? Station = null);

/// <param name="ListenUrl">Point de montage par défaut, à l'adresse publique d'AzuraCast.</param>
public sealed record NowPlayingStation(string? ListenUrl);

public sealed record NowPlayingListeners(int Total, int Unique, int Current);

public sealed record NowPlayingLive(bool IsLive, string? StreamerName, long? BroadcastStart);

public sealed record NowPlayingSong(long PlayedAt, int Duration, int Elapsed, int Remaining, Song Song);

public sealed record Song(string? Text, string? Artist, string? Title);

public sealed record AzuraCastMedia(
    int Id,
    string UniqueId,
    string Path,
    double Length,
    string? Title,
    string? Artist,
    string? Album = null,
    string? Genre = null,
    string? Isrc = null,
    long Size = 0,
    IReadOnlyDictionary<string, string?>? CustomFields = null,
    IReadOnlyList<AzuraCastMediaPlaylist>? Playlists = null,
    AzuraCastCues? ExtraMetadata = null)
{
    /// <summary>Playlists ajoutées une à une : les seules qu'une écriture remplace.</summary>
    public IReadOnlyList<int> DirectPlaylists =>
        [.. (Playlists ?? []).Where(p => p.Folder is null).Select(p => p.Id).Distinct().Order()];

    public IReadOnlyList<int> FolderPlaylists =>
        [.. (Playlists ?? []).Where(p => p.Folder is not null).Select(p => p.Id).Distinct().Order()];
}

/// <summary><c>extra_metadata</c> : secondes depuis le début du fichier, <c>amplify</c> en dB.</summary>
public sealed record AzuraCastCues(
    double? Amplify = null,
    double? CueIn = null,
    double? CueOut = null,
    double? FadeIn = null,
    double? FadeOut = null,
    double? CrossStartNext = null)
{
    public CuePoints ToPoints() => new(
        Milliseconds(CueIn), Milliseconds(CueOut), Milliseconds(FadeIn), Milliseconds(FadeOut),
        Milliseconds(CrossStartNext));

    // Lu dans les balises d'un fichier : n'importe quel nombre peut s'y trouver.
    private static int? Milliseconds(double? seconds) =>
        seconds is >= 0 and <= 86_400 ? (int)Math.Round(seconds.Value * 1000) : null;
}

/// <param name="Folder">Dossier qui rattache le fichier, nul s'il l'a été directement.</param>
public sealed record AzuraCastMediaPlaylist(int Id, string? Folder = null);

public sealed record AzuraCastPlaylist(
    int Id,
    string Name,
    string Type,
    string Source,
    int Weight,
    bool IsEnabled,
    bool IsJingle = false,
    IReadOnlyList<string?>? BackendOptions = null,
    IReadOnlyList<AzuraCastSchedule>? ScheduleItems = null);

/// <param name="StartTime">Format HHMM, heure de la station.</param>
public sealed record AzuraCastSchedule(
    int StartTime,
    int EndTime,
    IReadOnlyList<int>? Days = null,
    string? StartDate = null,
    string? EndDate = null,
    bool LoopOnce = false);

/// <summary>Entrée de <c>files/list</c>.</summary>
public sealed record AzuraCastEntry(string Path, string Type, AzuraCastMedia? Media);

internal sealed record AzuraCastStatus(bool Success, string? Message);

/// <summary>Corps d'erreur : <c>code</c> est un nombre côté AzuraCast, un texte côté plugin.</summary>
internal sealed record AzuraCastError(
    [property: JsonPropertyName("code")] System.Text.Json.JsonElement Code,
    string? Message,
    IReadOnlyList<string>? Media);
