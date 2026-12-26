using AzuraPortail.Core.Music;
using AzuraPortail.Core.Plays;
using AzuraPortail.Core.Schedules;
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
/// Part francophone (MUS-05), en nombre de titres : réalité d'après le journal unique, prévision d'après les
/// horloges, puis la rotation. La langue est celle du titre aujourd'hui : une correction vaut aussi pour le passé.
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

        var planned = await ClocksAsync(stationId, clock, from, to, tracks, IsDressing, cancellationToken);
        var rows = windows.Select(w =>
        {
            var inside = aired.Where(a => w.Window.DayOf(a.Local) is { } day && day >= from && day <= to).ToList();
            var mix = inside.Where(a => a.Kind == Kind.Music)
                .Aggregate(default(LanguageMix), (sum, a) => sum + LanguageMix.Of(a.Track!.Language));
            var forecast = Rotation.Forecast(entries, w.Window.Moments(from, to), planned);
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
        var heard = await PlayHistory.LoadAsync(db, stationId, start, end, tracks, cancellationToken);
        return [.. heard.Where(h => h.Kind != HeardKind.Ignored).Select(h => new Aired(
            clock.ToLocal(h.Play.StartedAt).DateTime,
            h.Kind switch
            {
                HeardKind.Portal => Kind.Excluded,
                HeardKind.Track => isDressing(h.Track!) ? Kind.Excluded : Kind.Music,
                _ => Kind.Unidentified,
            },
            h.Track))];
    }

    /// <summary>
    /// Ce que les horloges prévoient (MUS-04) : titres choisis pour une heure générée, sinon moyenne des
    /// catégories de l'heure type. Nul : l'AutoDJ d'AzuraCast.
    /// </summary>
    private async Task<Func<DateTime, LanguageMix?>> ClocksAsync(
        Guid stationId,
        StationClock clock,
        DateOnly from,
        DateOnly to,
        List<Track> tracks,
        Func<Track, bool> isDressing,
        CancellationToken cancellationToken)
    {
        var version = await db.ScheduleVersions.AsNoTracking()
            .Include(v => v.Slots).Include(v => v.Exceptions).AsSplitQuery()
            .Where(v => v.StationId == stationId && v.Status == ScheduleStatus.Published)
            .OrderByDescending(v => v.Number)
            .FirstOrDefaultAsync(cancellationToken);
        var (start, end) = (clock.DayOf(from).StartUtc, clock.DayOf(to.AddDays(1)).EndUtc);
        var byId = tracks.ToDictionary(t => t.Id);
        LanguageMix Mix(Track t) => LanguageMix.Of(isDressing(t) ? MusicRules.Instrumental : t.Language);

        var hours = (await db.ClockHours.AsNoTracking().Include(h => h.Picks)
                .Where(h => h.StationId == stationId && h.EndsAt > start && h.StartsAt < end)
                .ToListAsync(cancellationToken))
            .Select(h => (h.StartsAt, h.EndsAt, Mix: h.Picks
                .Where(p => !p.Reserve && p.TrackId is { } id && byId.ContainsKey(id))
                .Aggregate(default(LanguageMix), (sum, p) => sum + Mix(byId[p.TrackId!.Value]))))
            .Where(h => h.Mix.Total > 0)
            .OrderBy(h => h.StartsAt)
            .ToList();
        var blocks = version is null ? [] : ScheduleRules.Airings(version.ToContent(), clock, from, to.AddDays(1))
            .Where(b => b.Planned.ClockId is not null)
            .ToList();
        if (hours.Count == 0 && blocks.Count == 0)
        {
            return _ => null;
        }

        var categories = tracks.Where(t => t.RetiredAt == null && t.CategoryId != null)
            .GroupBy(t => t.CategoryId!.Value)
            .ToDictionary(g => g.Key, g => g.Aggregate(default(LanguageMix), (sum, t) => sum + Mix(t)) is var mix
                ? mix.Scale(1 / mix.Total)
                : default);
        var clocks = (await db.MusicClocks.AsNoTracking().Include(c => c.Slots)
                .Where(c => c.StationId == stationId).ToListAsync(cancellationToken))
            .ToDictionary(c => c.Id, c => c.Slots
                .Where(s => s.CategoryId is { } id && categories.ContainsKey(id))
                .Aggregate(default(LanguageMix), (sum, s) => sum + categories[s.CategoryId!.Value]));

        return local =>
        {
            var at = clock.Resolve(DateOnly.FromDateTime(local), TimeOnly.FromDateTime(local)).Utc;
            var hour = LastBefore(hours, h => h.StartsAt, at);
            var mix = hour >= 0 && at < hours[hour].EndsAt ? hours[hour].Mix : default;
            var block = LastBefore(blocks, b => b.StartUtc, at);
            if (mix.Total <= 0 && block >= 0 && at < blocks[block].EndUtc)
            {
                mix = clocks.GetValueOrDefault(blocks[block].Planned.ClockId!.Value);
            }

            return mix.Total > 0 ? mix.Scale(1 / mix.Total) : null;
        };
    }

    /// <summary>Rang du dernier élément commencé à cet instant, ou -1. La liste est triée.</summary>
    private static int LastBefore<T>(List<T> sorted, Func<T, DateTimeOffset> start, DateTimeOffset at)
    {
        var (low, high) = (0, sorted.Count);
        while (low < high)
        {
            var middle = (low + high) / 2;
            (low, high) = start(sorted[middle]) <= at ? (middle + 1, high) : (low, middle);
        }

        return low - 1;
    }
}
