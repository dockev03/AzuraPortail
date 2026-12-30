using AzuraPortail.Core.Music;
using AzuraPortail.Core.Plays;
using AzuraPortail.Core.Recordings;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Music;

internal enum HeardKind
{
    /// <summary>Titre de la bibliothèque.</summary>
    Track,

    /// <summary>Écran, chronique, son du portail.</summary>
    Portal,

    Unidentified,

    /// <summary>Le direct vu par AzuraCast : le studio en donne déjà le détail.</summary>
    Ignored,
}

/// <param name="Declared">
/// Titre saisi par l'auteur d'une émission enregistrée (QO-15), pas un passage prouvé. Non reconnu dans la
/// bibliothèque, sa durée est inconnue : fin égale au début.
/// </param>
internal readonly record struct Heard(Play Play, HeardKind Kind, Track? Track, bool Declared = false);

/// <summary>Relie le journal unique à la bibliothèque : H24 et direct, pour la part francophone et les écarts.</summary>
internal static class PlayHistory
{
    /// <param name="tracks">Tous les titres, retirés compris.</param>
    public static async Task<List<Heard>> LoadAsync(
        PortalDbContext db,
        Guid stationId,
        DateTimeOffset start,
        DateTimeOffset end,
        List<Track> tracks,
        CancellationToken cancellationToken)
    {
        var plays = await db.Plays.AsNoTracking()
            .Where(p => p.StationId == stationId && p.StartedAt >= start && p.StartedAt < end)
            .OrderBy(p => p.StartedAt)
            .ToListAsync(cancellationToken);
        var byId = tracks.ToDictionary(t => t.Id);
        var byRef = (await db.TrackMedia.AsNoTracking().Where(m => m.StationId == stationId)
            .ToListAsync(cancellationToken))
            .Where(m => byId.ContainsKey(m.TrackId))
            .ToDictionary(m => m.MediaRef, m => byId[m.TrackId], StringComparer.Ordinal);
        var portal = (await db.AudioVersions.AsNoTracking()
            .Where(v => v.AzuracastMediaId != null)
            .Select(v => v.AzuracastMediaId!)
            .ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);

        // Passage du studio sans fichier : ISRC, puis artiste et titre, seulement si un seul titre répond.
        var byIsrc = Unique(tracks, t => MusicRules.NormalizeIsrc(t.Isrc));
        var byName = Unique(tracks, t => NameKey(t.Artist, t.Title));
        var studio = plays.Where(p => p.Origin == PlayOrigin.Studio).ToList();
        var declared = await db.DeclaredTracks.AsNoTracking()
            .Where(t => t.StationId == stationId && t.StartedAt >= start && t.StartedAt < end)
            .ToListAsync(cancellationToken);
        return [.. plays.Select(Classify).Concat(declared.Select(Declared)).OrderBy(h => h.Play.StartedAt)];

        Heard Declared(DeclaredTrack line)
        {
            var found = (MusicRules.NormalizeIsrc(line.Isrc) is { } isrc ? byIsrc.GetValueOrDefault(isrc) : null)
                ?? (NameKey(line.Artist, line.Title) is { } name ? byName.GetValueOrDefault(name) : null);

            // Hors de la bibliothèque : la durée mesurée par le studio, sinon elle reste inconnue.
            var endedAt = line.StartedAt.AddMilliseconds(found?.AiredMs ?? line.DurationMs ?? 0);
            var play = new Play
            {
                StationId = line.StationId,
                EventId = $"declared:{line.Id}",
                Origin = PlayOrigin.H24,
                StartedAt = line.StartedAt,
                EndedAt = endedAt < line.PartEndedAt ? endedAt : line.PartEndedAt,
                Title = line.Title,
                Artist = line.Artist,
                Isrc = line.Isrc,
            };
            return new(play, found is null ? HeardKind.Unidentified : HeardKind.Track, found, Declared: true);
        }

        Heard Classify(Play play)
        {
            Track? found = null;
            if (play.MediaRef is { } media)
            {
                if (!byRef.TryGetValue(media, out found))
                {
                    return new(play, portal.Contains(media) || play.PlanItemId is not null || play.AudioVersionId is not null
                        ? HeardKind.Portal
                        : HeardKind.Unidentified, null);
                }
            }
            else if (play.AudioVersionId is not null)
            {
                return new(play, HeardKind.Portal, null);
            }
            else if (play.Origin == PlayOrigin.Studio)
            {
                found = (MusicRules.NormalizeIsrc(play.Isrc) is { } isrc ? byIsrc.GetValueOrDefault(isrc) : null)
                    ?? (NameKey(play.Artist, play.Title) is { } name ? byName.GetValueOrDefault(name) : null);
            }
            else if (play.Live && studio.Any(s => s.StartedAt < play.EndedAt && s.EndedAt > play.StartedAt))
            {
                return new(play, HeardKind.Ignored, null);
            }

            return new(play, found is null ? HeardKind.Unidentified : HeardKind.Track, found);
        }
    }

    /// <summary>Habillage : catégorie exclue des quotas, ou titre rangé seulement dans des playlists de jingles.</summary>
    public static async Task<Func<Track, bool>> DressingAsync(
        PortalDbContext db, Guid stationId, CancellationToken cancellationToken)
    {
        var categories = (await db.MusicCategories.AsNoTracking()
            .Where(c => c.StationId == stationId && c.ExcludedFromQuota)
            .Select(c => c.Id)
            .ToListAsync(cancellationToken)).ToHashSet();
        var jingles = (await db.Playlists.AsNoTracking()
            .Where(p => p.StationId == stationId && p.Jingle)
            .Select(p => p.AzuraCastId)
            .ToListAsync(cancellationToken)).ToHashSet();
        return track =>
            (track.CategoryId is { } category && categories.Contains(category))
            || (track.PlaylistIds.Count + track.FolderPlaylistIds.Count > 0
                && track.PlaylistIds.Concat(track.FolderPlaylistIds).All(jingles.Contains));
    }

    private static string? NameKey(string? artist, string? title)
    {
        var (first, second) = (MusicRules.Fold(artist), MusicRules.Fold(title));
        return first.Length == 0 || second.Length == 0 ? null : $"{first}\n{second}";
    }

    private static Dictionary<string, Track> Unique(List<Track> tracks, Func<Track, string?> key) =>
        tracks.Where(t => t.RetiredAt == null)
            .Select(t => (Key: key(t), Track: t))
            .Where(p => p.Key is not null)
            .GroupBy(p => p.Key!, StringComparer.Ordinal)
            .Where(g => g.Count() == 1)
            .ToDictionary(g => g.Key, g => g.Single().Track, StringComparer.Ordinal);
}
