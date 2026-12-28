using System.Text.RegularExpressions;

namespace AzuraPortail.Core.Music;

/// <summary>Écarts de début à début. Zéro : pas d'écart.</summary>
public sealed record SeparationRules(TimeSpan Title, TimeSpan Artist, TimeSpan Album);

/// <summary>Ce que les écarts comparent. Une clé vide n'est jamais séparée.</summary>
public sealed partial record TrackKeys(string Title, IReadOnlyList<string> Artists, string Album)
{
    /// <summary>Deux fichiers du même titre partagent leur clé. « A feat. B » compte pour A et pour B.</summary>
    public static TrackKeys Of(string? artist, string? title, string? album, string fallback)
    {
        var name = MusicRules.Fold(title);
        return new(
            name.Length == 0 ? fallback : $"{MusicRules.Fold(artist)}\n{name}",
            [.. Featuring().Split(artist ?? string.Empty).Select(MusicRules.Fold).Where(a => a.Length > 0).Distinct()],
            MusicRules.Fold(album));
    }

    [GeneratedRegex(@"\s*;\s*|[\s(\[]+(?:feat|ft|featuring)\b\.?\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Featuring();
}

public sealed record ClockCandidate(
    Guid TrackId,
    string MediaRef,
    Guid CategoryId,
    TrackKeys Keys,
    TimeSpan Duration,
    IReadOnlyList<QuotaWindow> Forbidden);

/// <param name="Dressing">Habillage : ni écart artiste, ni écart album.</param>
/// <param name="TitleRest">Écart titre propre à la catégorie.</param>
public sealed record ClockCategory(Guid Id, bool Dressing = false, TimeSpan? TitleRest = null);

/// <summary>Écran ou chronique du plan : occupe l'antenne à la fin du titre en cours.</summary>
public readonly record struct Interruption(DateTimeOffset At, TimeSpan Duration);

/// <summary>Titre déjà choisi pour une position. Il n'est pas remplacé, mais ses écarts sont jugés.</summary>
/// <param name="At">Heure estimée connue : les titres placés avant lui en tiennent compte.</param>
public readonly record struct FixedPick(ClockCandidate Track, bool Pinned, DateTimeOffset At);

/// <param name="Reserve">Titres ajoutés après la fin. Zéro : l'heure s'arrête à sa fin.</param>
/// <param name="Categories">Un élément par emplacement de l'heure type ; nul : catégorie supprimée.</param>
public sealed record HourRequest(
    DateTimeOffset Start,
    DateTimeOffset End,
    IReadOnlyList<ClockCategory?> Categories,
    IReadOnlyList<Interruption> Interruptions,
    IReadOnlyDictionary<int, FixedPick> Fixed,
    int Reserve = HourGenerator.ReserveTracks);

public sealed record HourPick(
    int Position,
    Guid? CategoryId,
    ClockCandidate? Track,
    DateTimeOffset At,
    bool Reserve,
    string Relaxed,
    string? Gap,
    DateTimeOffset? LastPlayedAt,
    int Candidates,
    int Eligible,
    bool Pinned);

/// <summary>Passages connus, réels ou prévus. Un titre prévu plus tard compte autant qu'un titre passé.</summary>
public sealed class PlayTimeline
{
    private readonly Dictionary<string, List<DateTimeOffset>> _titles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<DateTimeOffset>> _artists = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<DateTimeOffset>> _albums = new(StringComparer.Ordinal);
    private readonly SortedList<DateTimeOffset, string> _order = [];

    public void Add(TrackKeys keys, DateTimeOffset at)
    {
        Add(_titles, keys.Title, at);
        Add(_albums, keys.Album, at);
        foreach (var artist in keys.Artists)
        {
            Add(_artists, artist, at);
        }

        _order[at] = keys.Title;
    }

    public void Remove(TrackKeys keys, DateTimeOffset at)
    {
        Remove(_titles, keys.Title, at);
        Remove(_albums, keys.Album, at);
        foreach (var artist in keys.Artists)
        {
            Remove(_artists, artist, at);
        }

        if (_order.TryGetValue(at, out var title) && title == keys.Title)
        {
            _order.Remove(at);
        }
    }

    public DateTimeOffset? LastPlay(TrackKeys keys, DateTimeOffset at) =>
        _titles.TryGetValue(keys.Title, out var plays)
            ? plays.Where(p => p < at).Select(p => (DateTimeOffset?)p).Max()
            : null;

    /// <summary>Distance au passage le plus proche du même titre, avant ou après.</summary>
    public TimeSpan TitleDistance(TrackKeys keys, DateTimeOffset at) => Nearest(_titles, keys.Title, at);

    /// <summary>AzuraCast n'inscrit pas dans l'historique un titre identique au précédent : il serait sans preuve.</summary>
    public bool IsNeighbour(TrackKeys keys, DateTimeOffset at)
    {
        var (low, high) = (0, _order.Count);
        while (low < high)
        {
            var middle = (low + high) / 2;
            (low, high) = _order.Keys[middle] < at ? (middle + 1, high) : (low, middle);
        }

        return (low > 0 && _order.Values[low - 1] == keys.Title)
            || (low < _order.Count && _order.Values[low] == keys.Title);
    }

    /// <summary>Règle la plus gênante que ce titre enfreindrait à cette heure.</summary>
    /// <param name="tolerance">Retranchée des écarts, pour comparer une estimation à la réalité.</param>
    public string Broken(
        TrackKeys keys,
        ClockCategory category,
        SeparationRules rules,
        DateTimeOffset at,
        TimeSpan tolerance = default) =>
        Nearest(_titles, keys.Title, at) < (category.TitleRest ?? rules.Title) - tolerance ? Relaxation.Title
        : category.Dressing ? Relaxation.None
        : keys.Artists.Any(a => Nearest(_artists, a, at) < rules.Artist - tolerance) ? Relaxation.Artist
        : Nearest(_albums, keys.Album, at) < rules.Album - tolerance ? Relaxation.Album
        : Relaxation.None;

    private static void Add(Dictionary<string, List<DateTimeOffset>> plays, string key, DateTimeOffset at)
    {
        if (key.Length == 0)
        {
            return;
        }

        if (!plays.TryGetValue(key, out var list))
        {
            plays[key] = list = [];
        }

        list.Add(at);
    }

    private static void Remove(Dictionary<string, List<DateTimeOffset>> plays, string key, DateTimeOffset at)
    {
        if (plays.TryGetValue(key, out var list))
        {
            list.Remove(at);
            if (list.Count == 0)
            {
                plays.Remove(key);
            }
        }
    }

    private static TimeSpan Nearest(
        Dictionary<string, List<DateTimeOffset>> plays, string key, DateTimeOffset at) =>
        key.Length > 0 && plays.TryGetValue(key, out var list) ? list.Min(p => (p - at).Duration()) : TimeSpan.MaxValue;
}

/// <summary>
/// Remplit une heure type (MUS-03, MUS-04). Reprend les règles d'AntennaLive (CON-22) : catégorie visée, titre le
/// moins récemment passé, puis hasard. Fonction pure : l'heure et le hasard sont fournis.
/// </summary>
public static class HourGenerator
{
    /// <summary>Titres ajoutés après la fin estimée. Non joués, ils expirent à l'heure suivante.</summary>
    public const int ReserveTracks = 2;

    /// <summary>Borne d'une heure faite de sons très courts.</summary>
    public const int MaxPicks = 200;

    private static readonly string[] _steps = [Relaxation.None, Relaxation.Album, Relaxation.Artist, Relaxation.Title];

    /// <param name="timeline">Complétée avec les titres choisis : l'heure suivante en tient compte.</param>
    public static IReadOnlyList<HourPick> Generate(
        HourRequest request,
        ILookup<Guid, ClockCandidate> candidates,
        PlayTimeline timeline,
        SeparationRules rules,
        Func<DateTimeOffset, DateTime> toLocal,
        Random random)
    {
        var picks = new List<HourPick>();
        var interruptions = new Queue<Interruption>(request.Interruptions.OrderBy(i => i.At));
        var (at, reserve, empty) = (request.Start, 0, 0);
        foreach (var known in request.Fixed.Values)
        {
            timeline.Add(known.Track.Keys, known.At);
        }

        // Une heure type trop courte recommence ; un tour complet sans aucun titre arrête tout.
        while (picks.Count < MaxPicks && (request.Reserve == 0 ? at < request.End : reserve < request.Reserve)
            && empty < request.Categories.Count)
        {
            while (interruptions.TryPeek(out var next) && next.At <= at)
            {
                at += interruptions.Dequeue().Duration;
            }

            if (request.Reserve == 0 && at >= request.End)
            {
                break;
            }

            var position = picks.Count;
            var category = request.Categories[position % request.Categories.Count];
            var isReserve = at >= request.End;
            var pick = (request.Fixed.TryGetValue(position, out var given)
                    ? Keep(position, category, given)
                    : Choose(position, category)) with
            { Reserve = isReserve };
            picks.Add(pick);
            if (pick.Track is not { } track)
            {
                empty++;
                continue;
            }

            empty = 0;
            timeline.Add(track.Keys, at);
            at += track.Duration;
            reserve += isReserve ? 1 : 0;
        }

        foreach (var known in request.Fixed.Where(f => f.Key >= picks.Count).Select(f => f.Value))
        {
            timeline.Remove(known.Track.Keys, known.At); // Au-delà de la fin : il ne passera pas.
        }

        return picks;

        HourPick Keep(int position, ClockCategory? category, FixedPick given)
        {
            timeline.Remove(given.Track.Keys, given.At); // Remplacé par son heure exacte.
            var known = category ?? new ClockCategory(given.Track.CategoryId);
            var pool = candidates[known.Id].ToList();
            return new(
                position, category?.Id, given.Track, at, false,
                timeline.Broken(given.Track.Keys, known, rules, at), null, timeline.LastPlay(given.Track.Keys, at),
                pool.Count, pool.Count(c => IsFree(c) && Level(c, known) == Relaxation.None), given.Pinned);
        }

        HourPick Choose(int position, ClockCategory? category)
        {
            if (category is null)
            {
                return Nothing(position, null, ClockGap.NoCategory, 0);
            }

            var all = candidates[category.Id].ToList();
            var free = all.Where(IsFree).Select(c => (Track: c, Level: Level(c, category))).ToList();
            if (free.Count == 0)
            {
                return Nothing(
                    position, category.Id, all.Count == 0 ? ClockGap.NoTrack : ClockGap.Forbidden, all.Count);
            }

            var relaxed = _steps.First(step => free.Any(c => c.Level == step));
            var ranked = free.Where(c => c.Level == relaxed)
                .Select(c => (
                    c.Track,
                    Last: timeline.LastPlay(c.Track.Keys, at),
                    Distance: relaxed == Relaxation.Title ? timeline.TitleDistance(c.Track.Keys, at) : TimeSpan.Zero))
                .OrderByDescending(c => c.Distance)
                .ThenBy(c => c.Last ?? DateTimeOffset.MinValue)
                .ToList();
            var best = ranked[0];
            var ties = ranked.TakeWhile(c => c.Last == best.Last && c.Distance == best.Distance)
                .OrderBy(c => c.Track.TrackId).ToList();
            var chosen = ties[random.Next(ties.Count)];
            return new(
                position, category.Id, chosen.Track, at, false, relaxed, null, chosen.Last, all.Count,
                free.Count(c => c.Level == Relaxation.None), false);
        }

        HourPick Nothing(int position, Guid? category, string gap, int count) =>
            new(position, category, null, at, false, Relaxation.None, gap, null, count, 0, false);

        bool IsFree(ClockCandidate c) => !IsForbidden(c, toLocal(at)) && !timeline.IsNeighbour(c.Keys, at);

        string Level(ClockCandidate c, ClockCategory category) => timeline.Broken(c.Keys, category, rules, at);
    }

    public static bool IsForbidden(ClockCandidate track, DateTime local) =>
        track.Forbidden.Any(window => window.DayOf(local) is not null);

    /// <summary>Découpe un créneau à chaque heure pile de la station.</summary>
    public static IEnumerable<(DateTimeOffset Start, DateTimeOffset End)> Hours(
        DateTimeOffset start, DateTimeOffset end, Func<DateTimeOffset, DateTime> toLocal)
    {
        while (start < end)
        {
            var local = toLocal(start);
            var next = start + TimeSpan.FromHours(1) - TimeSpan.FromTicks(local.Ticks % TimeSpan.TicksPerHour);
            var stop = next < end ? next : end;
            yield return (start, stop);
            start = stop;
        }
    }
}
