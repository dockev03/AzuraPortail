using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Music;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AzuraPortail.Infrastructure.Music;

/// <summary>
/// Copie la bibliothèque d'AzuraCast (MUS-01). Une panne ne change rien ; un titre n'est marqué retiré qu'après
/// deux passages sans lui. Les sons du portail (<c>portail/</c>) n'en font pas partie.
/// </summary>
public sealed partial class LibrarySync(
    PortalDbContext db,
    IAzuraCastClient azuraCast,
    AuditLog audit,
    TimeProvider timeProvider,
    ILogger<LibrarySync> logger) : IJobHandler
{
    public const string Type = "library.sync";

    /// <summary>AzuraCast rend une liste vide alors que la bibliothèque ne l'était pas.</summary>
    public const string EmptyLibrary = "library_empty";

    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

    /// <summary>Deux demandes rapprochées ne suffisent pas à retirer un titre.</summary>
    public static readonly TimeSpan RetireAfter = TimeSpan.FromMinutes(10);

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        if (await db.FirstStationIdAsync(cancellationToken) is not { } stationId)
        {
            return;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LibraryLock.TakeAsync(db, cancellationToken);
        var state = await db.LibraryStates.SingleOrDefaultAsync(s => s.StationId == stationId, cancellationToken);
        if (state is null)
        {
            state = new LibraryState { StationId = stationId };
            db.LibraryStates.Add(state);
        }

        state.LastAttemptAt = timeProvider.GetUtcNow();
        state.Error = await ApplyAsync(stationId, cancellationToken);
        if (state.Error is null)
        {
            state.LastSuccessAt = state.LastAttemptAt;
        }
        else
        {
            LogFailed(state.Error);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <returns>Nul si la copie est à jour, sinon le motif ; rien n'est alors changé.</returns>
    private async Task<string?> ApplyAsync(Guid stationId, CancellationToken cancellationToken)
    {
        IReadOnlyList<AzuraCastMedia> files;
        IReadOnlyList<AzuraCastPlaylist> playlists;
        try
        {
            files = await azuraCast.GetFilesAsync(cancellationToken);
            playlists = await azuraCast.GetPlaylistsAsync(cancellationToken);
        }
        catch (AzuraCastException exception)
        {
            return exception.Code;
        }

        var media = files
            .Where(f => !IsPortalSound(f.Path))
            .DistinctBy(f => f.UniqueId)
            .ToList();
        var tracks = await db.Tracks.Where(t => t.StationId == stationId).ToListAsync(cancellationToken);
        if (files.Count == 0 && tracks.Any(t => t.RetiredAt is null))
        {
            return EmptyLibrary;
        }

        var now = timeProvider.GetUtcNow();
        await CopyPlaylistsAsync(stationId, playlists, now, cancellationToken);
        var byRef = (await db.TrackMedia.Where(m => m.StationId == stationId).ToListAsync(cancellationToken))
            .ToDictionary(m => m.MediaRef, m => m.TrackId, StringComparer.Ordinal);
        var byId = tracks.ToDictionary(t => t.Id);

        var seen = new Dictionary<Guid, AzuraCastMedia>();
        var unknown = new Dictionary<Guid, AzuraCastMedia>();
        foreach (var file in media)
        {
            if (byRef.TryGetValue(file.UniqueId, out var id) && !seen.ContainsKey(id))
            {
                seen[id] = file;
            }
            else
            {
                unknown[Guid.CreateVersion7()] = file;
            }
        }

        var matches = Reattachment.Match(
            [.. tracks.Where(t => !seen.ContainsKey(t.Id)).Select(Signature)],
            [.. unknown.Select(pair => Signature(pair.Key, pair.Value))]);
        foreach (var (key, file) in unknown)
        {
            if (matches.TryGetValue(key, out var trackId))
            {
                seen[trackId] = file;
                Record(stationId, AuditActions.TrackReattached, byId[trackId], new { byId[trackId].Path }, new { file.Path });
                Remember(stationId, trackId, file.UniqueId, byRef);
                continue;
            }

            var track = new Track
            {
                StationId = stationId,
                AzuraCastId = file.Id,
                MediaRef = file.UniqueId,
                Path = file.Path,
            };
            Copy(track, file);
            db.Tracks.Add(track);
            Remember(stationId, track.Id, file.UniqueId, byRef);
        }

        foreach (var track in tracks)
        {
            if (seen.TryGetValue(track.Id, out var file))
            {
                // Même identifiant, autre durée : le fichier a été remplacé. Les champs du portail restent.
                if (track.MediaRef == file.UniqueId && Math.Abs(track.LengthMs - LengthMs(file)) > 1000)
                {
                    Record(stationId, AuditActions.TrackFileReplaced, track,
                        new { track.Title, track.Artist, track.LengthMs },
                        new { file.Title, file.Artist, LengthMs = LengthMs(file) });

                    // Mesurés sur l'ancien son.
                    (track.IntroEndMs, track.OutroStartMs) = (null, null);
                }

                if (track.RetiredAt is not null)
                {
                    Record(stationId, AuditActions.TrackRestored, track, after: new { file.Path });
                }

                track.MissingSince = null;
                track.RetiredAt = null;
                Copy(track, file);
            }
            else if (track.RetiredAt is null)
            {
                if (track.MissingSince is not { } since)
                {
                    track.MissingSince = now;
                }
                else if (now - since >= RetireAfter)
                {
                    track.RetiredAt = now;
                    Record(stationId, AuditActions.TrackRetired, track, before: new { track.Path });
                }
            }
        }

        return null;
    }

    private async Task CopyPlaylistsAsync(
        Guid stationId,
        IReadOnlyList<AzuraCastPlaylist> playlists,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var known = await db.Playlists.Where(p => p.StationId == stationId).ToListAsync(cancellationToken);
        foreach (var remote in playlists)
        {
            if (known.Find(p => p.AzuraCastId == remote.Id) is { } playlist)
            {
                PlaylistCopy.Apply(playlist, remote);
            }
            else
            {
                db.Playlists.Add(PlaylistCopy.New(stationId, remote));
            }
        }

        foreach (var gone in known.Where(p => playlists.All(remote => remote.Id != p.AzuraCastId)))
        {
            if (gone.Attached)
            {
                audit.Add(stationId, AuditActions.PlaylistRemoved, "playlist", gone.Id, gone.Name);
            }

            gone.DeletedAt = now;
        }
    }

    private void Remember(Guid stationId, Guid trackId, string mediaRef, Dictionary<string, Guid> byRef)
    {
        if (byRef.TryAdd(mediaRef, trackId))
        {
            db.TrackMedia.Add(new TrackMedia { StationId = stationId, TrackId = trackId, MediaRef = mediaRef });
        }
    }

    private static void Copy(Track track, AzuraCastMedia file)
    {
        track.AzuraCastId = file.Id;
        track.MediaRef = file.UniqueId;
        track.Path = file.Path;
        track.Title = Text(file.Title, MusicRules.MaxTextLength);
        track.Artist = Text(file.Artist, MusicRules.MaxTextLength);
        track.Album = Text(file.Album, MusicRules.MaxAlbumLength);
        track.Genre = Text(file.Genre, MusicRules.MaxTextLength);
        track.Isrc = Text(file.Isrc, Core.Plays.Play.MaxIsrcLength);
        track.LengthMs = LengthMs(file);
        track.Size = file.Size;
        track.Cues = (file.ExtraMetadata ?? new()).ToPoints() with
        {
            IntroEndMs = track.IntroEndMs,
            OutroStartMs = track.OutroStartMs,
        };
        if (!track.PlaylistIds.SequenceEqual(file.DirectPlaylists))
        {
            track.PlaylistIds = [.. file.DirectPlaylists];
        }

        if (!track.FolderPlaylistIds.SequenceEqual(file.FolderPlaylists))
        {
            track.FolderPlaylistIds = [.. file.FolderPlaylists];
        }

        Prefill(track, file);
        track.SearchText = LibraryText.Search(track);
    }

    /// <summary>
    /// Champs personnalisés <c>label</c>, <c>composer</c>, <c>bpm</c> et <c>language</c> d'AzuraCast, s'ils
    /// existent. Ne remplit que le vide, jamais un champ saisi à la main, et rien n'est réécrit là-bas.
    /// </summary>
    private static void Prefill(Track track, AzuraCastMedia file)
    {
        string? Read(string name) =>
            !track.EditedFields.Contains(name)
            && file.CustomFields?.GetValueOrDefault(name)?.Trim() is { Length: > 0 } value
                ? value
                : null;

        track.Label ??= Read("label") is { } label ? Text(label, MusicRules.MaxCreditLength) : null;
        track.Composer ??= Read("composer") is { } composer ? Text(composer, MusicRules.MaxCreditLength) : null;
        track.Language ??= MusicRules.NormalizeLanguage(Read("language"));
        if (track.Bpm is null
            && double.TryParse(Read("bpm"), System.Globalization.CultureInfo.InvariantCulture, out var tempo)
            && tempo is >= MusicRules.MinBpm and <= MusicRules.MaxBpm)
        {
            track.Bpm = (int)Math.Round(tempo);
        }
    }

    private static string Text(string? value, int maxLength)
    {
        var text = (value ?? string.Empty).Replace("\0", string.Empty, StringComparison.Ordinal).Trim();
        return text.Length <= maxLength ? text : text[..maxLength];
    }

    private static int LengthMs(AzuraCastMedia file) => (int)Math.Round(file.Length * 1000);

    private static bool IsPortalSound(string path) =>
        path.StartsWith($"{PortalPaths.Root}/", StringComparison.OrdinalIgnoreCase);

    private static TrackSignature Signature(Track track) =>
        new(track.Id, track.Isrc, track.Artist, track.Title, track.LengthMs, track.Size);

    private static TrackSignature Signature(Guid key, AzuraCastMedia file) =>
        new(key, file.Isrc, file.Artist ?? string.Empty, file.Title ?? string.Empty, LengthMs(file), file.Size);

    private void Record(
        Guid stationId, string action, Track track, object? before = null, object? after = null) =>
        audit.Add(stationId, action, "track", track.Id, LibraryText.Label(track), before, after);

    [LoggerMessage(LogLevel.Warning, "Synchronisation de la bibliothèque impossible : {Code}.")]
    private partial void LogFailed(string code);
}
