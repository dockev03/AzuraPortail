using System.Text.Json.Serialization;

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
    IReadOnlyDictionary<string, string?>? CustomFields = null);

/// <summary>Entrée de <c>files/list</c>.</summary>
public sealed record AzuraCastEntry(string Path, string Type, AzuraCastMedia? Media);

internal sealed record AzuraCastStatus(bool Success, string? Message);

/// <summary>Corps d'erreur : <c>code</c> est un nombre côté AzuraCast, un texte côté plugin.</summary>
internal sealed record AzuraCastError(
    [property: JsonPropertyName("code")] System.Text.Json.JsonElement Code,
    string? Message,
    IReadOnlyList<string>? Media);
