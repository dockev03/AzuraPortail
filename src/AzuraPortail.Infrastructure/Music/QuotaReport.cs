using AzuraPortail.Core.Music;
using AzuraPortail.Core.Plays;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Music;

public sealed record QuotaCounts(int French, int Other, int Unknown, int Instrumental);

/// <param name="Id">Nul : toute la journée, sans seuil.</param>
/// <param name="Excluded">Passages d'habillage et sons du portail.</param>
/// <param name="Unidentified">Passages sans titre de la bibliothèque, hors du pourcentage.</param>
public sealed record QuotaRow(
    Guid? Id,
    string? Name,
    int Days,
    TimeOnly Start,
    TimeOnly End,
    int? Threshold,
    QuotaCounts Aired,
    double? Share,
    double? HighShare,
    double? ForecastShare,
    double? ForecastHighShare,
    int Excluded,
    int Unidentified);

public sealed record UnknownTrack(Guid Id, string Title, string Artist, int Plays);

/// <param name="IgnoredPlaylists">Actives, mais absentes de la prévision.</param>
/// <param name="Incomplete">La collecte du journal a des trous sur la période.</param>
public sealed record QuotaData(
    IReadOnlyList<QuotaRow> Rows,
    IReadOnlyList<UnknownTrack> UnknownTracks,
    int UnknownInRotation,
    IReadOnlyList<string> IgnoredPlaylists,
    bool Incomplete);

/// <summary>
/// Part francophone (MUS-05), en nombre de titres : réalité d'après le journal unique, prévision d'après la
/// rotation. La langue est celle du titre aujourd'hui : une correction vaut aussi pour le passé.
/// </summary>
public sealed class QuotaReport(PortalDbContext db, TimeProvider timeProvider)
{
    public const int MaxDays = 366;

    private const int MaxUnknownTracks = 50;

    private enum Kind
    {
        Music,
        Excluded,
        Unidentified,
        Ignored,
    }

    private readonly record struct Aired(DateTime Local, Kind Kind, Track? Track);

    public async Task<QuotaData> BuildAsync(
        Guid stationId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var timeZone = await db.Stations.Where(s => s.Id == stationId).Select(s => s.TimeZone)
            .SingleAsync(cancellationToken);
        var clock = StationClock.TryCreate(timeZone, timeProvider)
            ?? throw new InvalidOperationException("Fuseau de la station inconnu.");

        // Une tranche qui passe minuit finit le lendemain de la période.
        var start = clock.DayOf(from).StartUtc;
        var end = clock.DayOf(to.AddDays(1)).EndUtc;

        var tracks = await db.Tracks.AsNoTracking().Where(t => t.StationId == stationId)
            .ToListAsync(cancellationToken);
        var playlists = await db.Playlists.AsNoTracking().Where(p => p.StationId == stationId)
            .ToListAsync(cancellationToken);
        var excludedCategories = (await db.MusicCategories.AsNoTracking()
            .Where(c => c.StationId == stationId && c.ExcludedFromQuota)
            .Select(c => c.Id)
            .ToListAsync(cancellationToken)).ToHashSet();
        var jingles = playlists.Where(p => p.Jingle).Select(p => p.AzuraCastId).ToHashSet();

        bool IsDressing(Track track) =>
            (track.CategoryId is { } category && excludedCategories.Contains(category))
            || (track.PlaylistIds.Count + track.FolderPlaylistIds.Count > 0
                && track.PlaylistIds.Concat(track.FolderPlaylistIds).All(jingles.Contains));

        var aired = await AiredAsync(stationId, clock, start, end, tracks, IsDressing, cancellationToken);

        var songs = playlists.ToDictionary(p => p.AzuraCastId, _ => default(LanguageMix));
        var active = tracks.Where(t => t.RetiredAt == null).ToList();
        foreach (var track in active)
        {
            // Un titre d'habillage occupe l'antenne sans être une chanson : il sort du calcul.
            var mix = LanguageMix.Of(IsDressing(track) ? MusicRules.Instrumental : track.Language);
            foreach (var id in track.PlaylistIds.Union(track.FolderPlaylistIds))
            {
                if (songs.TryGetValue(id, out var sum))
                {
                    songs[id] = sum + mix;
                }
            }
        }

        var entries = playlists.Select(p => new RotationEntry(p, songs[p.AzuraCastId])).ToList();
        var slots = await db.QuotaSlots.AsNoTracking().Where(s => s.StationId == stationId)
            .OrderBy(s => s.Start).ThenBy(s => s.Name)
            .ToListAsync(cancellationToken);
        var windows = slots
            .Select(s => (Id: (Guid?)s.Id, Name: (string?)s.Name, s.Window, Threshold: (int?)s.Threshold))
            .Prepend((Id: null, Name: null, Window: QuotaWindow.Always, Threshold: null));

        var rows = windows.Select(w =>
        {
            var inside = aired.Where(a => w.Window.DayOf(a.Local) is { } day && day >= from && day <= to).ToList();
            var mix = inside.Where(a => a.Kind == Kind.Music)
                .Aggregate(default(LanguageMix), (sum, a) => sum + LanguageMix.Of(a.Track!.Language));
            var forecast = Rotation.Forecast(entries, w.Window.Moments(from, to));
            return new QuotaRow(
                w.Id,
                w.Name,
                w.Window.Days,
                w.Window.Start,
                w.Window.End,
                w.Threshold,
                new((int)mix.French, (int)mix.Other, (int)mix.Unknown, (int)mix.Instrumental),
                mix.Share,
                mix.HighShare,
                forecast.Share,
                forecast.HighShare,
                inside.Count(a => a.Kind == Kind.Excluded),
                inside.Count(a => a.Kind == Kind.Unidentified));
        }).ToList();

        var unknown = aired
            .Where(a => a.Kind == Kind.Music && a.Track!.Language is null
                && DateOnly.FromDateTime(a.Local) >= from && DateOnly.FromDateTime(a.Local) <= to)
            .GroupBy(a => a.Track!.Id)
            .Select(g => new UnknownTrack(g.Key, g.First().Track!.Title, g.First().Track!.Artist, g.Count()))
            .OrderByDescending(t => t.Plays).ThenBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase)
            .Take(MaxUnknownTracks)
            .ToList();

        var enabled = playlists.Where(p => p is { Enabled: true, Jingle: false }).ToList();
        var inRotation = enabled.Select(p => p.AzuraCastId).ToHashSet();
        var periodEnd = clock.DayOf(to).EndUtc;
        return new(
            rows,
            unknown,
            active.Count(t => t.Language is null && !IsDressing(t)
                && t.PlaylistIds.Concat(t.FolderPlaylistIds).Any(inRotation.Contains)),
            [.. enabled.Where(p => !Rotation.IsForecast(p)).Select(p => p.Name).Order()],
            await db.PlayGaps.AnyAsync(
                g => g.StationId == stationId && g.Status != PlayGapStatus.Filled && g.StartedAt < periodEnd
                    && (g.EndedAt == null || g.EndedAt > start),
                cancellationToken));
    }

    private async Task<List<Aired>> AiredAsync(
        Guid stationId,
        StationClock clock,
        DateTimeOffset start,
        DateTimeOffset end,
        List<Track> tracks,
        Func<Track, bool> isDressing,
        CancellationToken cancellationToken)
    {
        var plays = await db.Plays.AsNoTracking()
            .Where(p => p.StationId == stationId && p.StartedAt >= start && p.StartedAt < end)
            .OrderBy(p => p.StartedAt)
            .ToListAsync(cancellationToken);
        var byId = tracks.ToDictionary(t => t.Id);
        var byRef = (await db.TrackMedia.AsNoTracking().Where(m => m.StationId == stationId)
            .ToListAsync(cancellationToken))
            .ToDictionary(m => m.MediaRef, m => byId[m.TrackId], StringComparer.Ordinal);
        var portal = (await db.AudioVersions.AsNoTracking()
            .Where(v => v.AzuracastMediaId != null)
            .Select(v => v.AzuracastMediaId!)
            .ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);

        // Passage du studio sans fichier : ISRC, puis artiste et titre, seulement si un seul titre répond.
        var byIsrc = Unique(tracks, t => MusicRules.NormalizeIsrc(t.Isrc));
        var byName = Unique(tracks, t => NameKey(t.Artist, t.Title));
        var studio = plays.Where(p => p.Origin == PlayOrigin.Studio).ToList();

        return [.. plays.Select(play =>
        {
            var (kind, track) = Classify(play);
            return new Aired(clock.ToLocal(play.StartedAt).DateTime, kind, track);
        })];

        (Kind, Track?) Classify(Play play)
        {
            Track? found = null;
            if (play.MediaRef is { } media)
            {
                if (!byRef.TryGetValue(media, out found))
                {
                    return (portal.Contains(media) || play.PlanItemId is not null || play.AudioVersionId is not null
                        ? Kind.Excluded
                        : Kind.Unidentified, null);
                }
            }
            else if (play.AudioVersionId is not null)
            {
                return (Kind.Excluded, null);
            }
            else if (play.Origin == PlayOrigin.Studio)
            {
                found = (MusicRules.NormalizeIsrc(play.Isrc) is { } isrc ? byIsrc.GetValueOrDefault(isrc) : null)
                    ?? (NameKey(play.Artist, play.Title) is { } name ? byName.GetValueOrDefault(name) : null);
            }
            else if (play.Live && studio.Any(s => s.StartedAt < play.EndedAt && s.EndedAt > play.StartedAt))
            {
                // Le direct vu par AzuraCast : le studio en donne déjà le détail.
                return (Kind.Ignored, null);
            }

            return found is null ? (Kind.Unidentified, null)
                : isDressing(found) ? (Kind.Excluded, found)
                : (Kind.Music, found);
        }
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
