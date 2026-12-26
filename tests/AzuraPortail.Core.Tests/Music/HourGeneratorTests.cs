using AzuraPortail.Core.Music;
using AzuraPortail.Core.Time;
using Xunit;

namespace AzuraPortail.Core.Tests.Music;

/// <summary>MUS-03 et MUS-04. Reprend les cas du générateur d'AntennaLive (CON-22), plus ceux du portail.</summary>
public sealed class HourGeneratorTests
{
    private static readonly DateTimeOffset _start = new(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly SeparationRules _rules =
        new(TimeSpan.FromHours(4), TimeSpan.FromHours(1), TimeSpan.FromHours(1));

    private static readonly SeparationRules _none = new(TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero);

    private readonly Guid _category = Guid.CreateVersion7();
    private readonly PlayTimeline _timeline = new();
    private readonly List<ClockCandidate> _tracks = [];

    [Fact]
    public void Only_the_slot_category_is_used()
    {
        var other = Guid.CreateVersion7();
        Track("A", "1");
        Track("B", "2", category: other);

        var picks = Generate(_none, categories: [new(_category), new(other)]);

        Assert.All(picks, p => Assert.Equal(p.Position % 2 == 0 ? "a\n1" : "b\n2", p.Track!.Keys.Title));
    }

    [Fact]
    public void Never_played_comes_first_then_the_oldest()
    {
        Track("A", "recent", at: -5);
        Track("B", "old", at: -30);
        Track("C", "new");

        Assert.Equal(["c\nnew", "b\nold", "a\nrecent"], Titles(Generate(_rules)).Take(3));
    }

    [Theory]
    [InlineData(239, Relaxation.Title)]
    [InlineData(240, Relaxation.None)]
    public void A_title_rests_from_start_to_start(int minutes, string relaxed)
    {
        Track("A", "1", at: -minutes / 60.0);
        _timeline.Add(TrackKeys.Of("Z", "between", "", "z"), _start.AddMinutes(-4)); // Jamais deux fois de suite.

        Assert.Equal(relaxed, Generate(_rules)[0].Relaxed);
    }

    [Fact]
    public void A_category_can_have_its_own_rest()
    {
        Track("A", "1", at: -2);

        Assert.Equal(Relaxation.None, Generate(
            _rules, categories: [new(_category, TitleRest: TimeSpan.FromHours(1))])[0].Relaxed);
    }

    [Fact]
    public void Rules_are_lifted_in_order_album_artist_title()
    {
        Track("X", "played", album: "Best", at: -0.5);
        _tracks.Clear();
        Track("Y", "same album", album: "Best");
        Assert.Equal(Relaxation.Album, Generate(_rules)[0].Relaxed);

        _tracks.Clear();
        Track("X", "same artist");
        Assert.Equal(Relaxation.Artist, Generate(_rules)[0].Relaxed);

        // Un titre reposé d'un artiste récent passe avant un titre récent d'un artiste reposé.
        Track("Z", "tired", at: -3);
        Assert.Equal("x\nsameartist", Titles(Generate(_rules))[0]);

        _tracks.RemoveAt(0);
        Assert.Equal(Relaxation.Title, Generate(_rules)[0].Relaxed);
    }

    [Fact]
    public void Dressing_and_unknown_artists_are_not_separated()
    {
        Track("Station", "jingle 1", album: "Habillage");
        Track("Station", "jingle 2", album: "Habillage");
        Assert.All(
            Generate(_rules, categories: [new(_category, Dressing: true)]).Take(2),
            p => Assert.Equal(Relaxation.None, p.Relaxed));

        _tracks.Clear();
        Track("", "unknown 1");
        Track("", "unknown 2");
        Assert.All(Generate(_rules).Take(2), p => Assert.Equal(Relaxation.None, p.Relaxed));
    }

    [Theory]
    [InlineData("A feat. B")]
    [InlineData("A ft B")]
    [InlineData("B; A")]
    [InlineData("a")]
    public void A_guest_counts_as_an_artist(string artist)
    {
        Track("A", "solo", at: -0.5);
        _tracks.Clear();
        Track(artist, "duo");

        Assert.Equal(Relaxation.Artist, Generate(_rules)[0].Relaxed);
    }

    [Fact]
    public void Band_names_are_not_split()
    {
        Assert.Single(TrackKeys.Of("Simon & Garfunkel", "Cecilia", "", "x").Artists);
        Assert.Single(TrackKeys.Of("Daft Punk", "Aerodynamic", "", "x").Artists);
    }

    [Fact]
    public void Picks_count_for_the_next_slots_and_the_next_hour()
    {
        for (var i = 0; i < 60; i++)
        {
            Track($"Artist {i}", $"{i}");
        }

        var first = Generate(_rules, keep: true);
        var next = Generate(_rules, _start.AddHours(1));

        var titles = Titles([.. first, .. next]);
        Assert.Equal(titles.Count, titles.Distinct().Count());
        Assert.All(first, p => Assert.Equal(Relaxation.None, p.Relaxed));
    }

    [Fact]
    public void A_later_play_counts_too()
    {
        Track("A", "soon", at: 2);
        Track("B", "far", at: 5);

        Assert.Equal("b\nfar", Titles(Generate(_rules))[0]);
    }

    [Fact]
    public void The_same_seed_gives_the_same_hour()
    {
        for (var i = 0; i < 30; i++)
        {
            Track($"Artist {i}", $"{i}");
        }

        Assert.Equal(Titles(Generate(_none, seed: 7)), Titles(Generate(_none, seed: 7)));
    }

    [Fact]
    public void An_hour_is_filled_with_two_reserves_and_shortened_by_breaks()
    {
        for (var i = 0; i < 40; i++)
        {
            Track($"Artist {i}", $"{i}", minutes: 4);
        }

        var full = Generate(_rules);
        Assert.Equal(17, full.Count);
        Assert.Equal([15, 16], full.Where(p => p.Reserve).Select(p => p.Position));

        // Un écran de 4 min dû à 12 h 10 passe après le titre en cours, à 12 h 12.
        var cut = Generate(_rules, interruptions: [new(_start.AddMinutes(10), TimeSpan.FromMinutes(4))]);
        Assert.Equal(16, cut.Count);
        Assert.Equal(_start.AddMinutes(8), cut[2].At);
        Assert.Equal(_start.AddMinutes(16), cut[3].At);
    }

    [Fact]
    public void A_forbidden_window_is_never_lifted()
    {
        var evening = new QuotaWindow(QuotaSlot.AllDays, new(14, 0), new(15, 0)); // 12 h UTC, à Paris.
        Track("A", "1", forbidden: evening);
        var picks = Generate(_none);
        Assert.Equal((ClockGap.Forbidden, 1, 0), (picks[0].Gap, picks[0].Candidates, picks[0].Eligible));
        Assert.Single(picks);

        Assert.NotNull(Generate(_none, _start.AddHours(1))[0].Track);
    }

    [Fact]
    public void The_same_title_never_follows_itself()
    {
        Track("A", "1");
        var alone = Generate(_none);
        Assert.NotNull(alone[0].Track);
        Assert.Equal(ClockGap.Forbidden, alone[1].Gap);

        // Deux fichiers du même titre restent le même titre.
        Track("a", "1");
        Assert.Equal(ClockGap.Forbidden, Generate(_none, _start.AddDays(1))[1].Gap);
    }

    [Fact]
    public void Empty_slots_are_skipped_and_explained()
    {
        var empty = Guid.CreateVersion7();
        Track("A", "1");
        Track("B", "2");

        var picks = Generate(_none, categories: [null, new(empty), new(_category)]);

        Assert.Equal(
            [ClockGap.NoCategory, ClockGap.NoTrack, null], picks.Take(3).Select(p => p.Gap));
        Assert.Equal(_start, picks[2].At);
        Assert.True(picks[^1].Reserve);
    }

    [Fact]
    public void A_fixed_title_stays_and_the_others_adapt()
    {
        for (var i = 0; i < 40; i++)
        {
            Track($"Artist {i}", $"{i}");
        }

        var pinned = Track("Star", "hit");
        Track("Star", "other hit");
        var picks = Generate(_rules, known: new() { [3] = new(pinned, true, _start.AddMinutes(12)) });

        Assert.Equal((pinned, true), (picks[3].Track, picks[3].Pinned));
        Assert.DoesNotContain("star\notherhit", Titles(picks));
        Assert.Single(Titles(picks), "star\nhit");
    }

    [Fact]
    public void A_fixed_title_that_breaks_a_rule_is_reported()
    {
        Track("B", "2");
        var pinned = Track("A", "1", at: -1);

        var pick = Generate(_rules, known: new() { [0] = new(pinned, true, _start) })[0];

        Assert.Equal((pinned, Relaxation.Title), (pick.Track, pick.Relaxed));
    }

    [Theory]
    [InlineData("2026-03-29T00:00:00Z", "2026-03-29T03:00:00Z", 3)] // De 1 h à 5 h, sans 2 h.
    [InlineData("2026-10-25T00:00:00Z", "2026-10-25T03:00:00Z", 3)] // De 2 h à 4 h, avec 2 h deux fois.
    [InlineData("2026-06-10T10:20:00Z", "2026-06-10T12:10:00Z", 3)] // 12 h 20 à 14 h 10.
    public void Hours_start_on_the_station_hour(string from, string to, int count)
    {
        var hours = HourGenerator.Hours(At(from), At(to), Paris).ToList();

        Assert.Equal(count, hours.Count);
        Assert.Equal((At(from), At(to)), (hours[0].Start, hours[^1].End));
        Assert.All(hours.Skip(1), h => Assert.Equal(0, Paris(h.Start).Minute));
        Assert.All(hours.Zip(hours.Skip(1)), p => Assert.Equal(p.First.End, p.Second.Start));
    }

    [Theory]
    [InlineData("Asia/Kolkata", 30)] // UTC+5:30 : l'heure pile locale n'est pas celle de l'UTC.
    [InlineData("Europe/Paris", 0)]
    public void Hours_follow_half_hour_zones(string zone, int minute)
    {
        var clock = StationClock.TryCreate(zone, TimeProvider.System)!;
        var hours = HourGenerator.Hours(_start, _start.AddHours(2), at => clock.ToLocal(at).DateTime).ToList();

        Assert.Equal(minute, hours[0].End.Minute);
    }

    private ClockCandidate Track(
        string artist, string title, string album = "", double? at = null, double minutes = 4,
        Guid? category = null, QuotaWindow? forbidden = null)
    {
        var id = Guid.CreateVersion7();
        var track = new ClockCandidate(
            id, id.ToString("N"), category ?? _category, TrackKeys.Of(artist, title, album, id.ToString("N")),
            TimeSpan.FromMinutes(minutes), forbidden is { } window ? [window] : []);
        _tracks.Add(track);
        if (at is { } hours)
        {
            _timeline.Add(track.Keys, _start.AddHours(hours));
        }

        return track;
    }

    /// <param name="keep">Garde les titres choisis dans les passages, pour l'heure suivante.</param>
    private IReadOnlyList<HourPick> Generate(
        SeparationRules rules,
        DateTimeOffset? start = null,
        IReadOnlyList<ClockCategory?>? categories = null,
        IReadOnlyList<Interruption>? interruptions = null,
        Dictionary<int, FixedPick>? known = null,
        int seed = 1,
        bool keep = false)
    {
        var from = start ?? _start;
        var picks = HourGenerator.Generate(
            new(from, from.AddHours(1), categories ?? [new(_category)], interruptions ?? [], known ?? []),
            _tracks.ToLookup(t => t.CategoryId), _timeline, rules, Paris, new Random(seed));
        foreach (var pick in keep ? [] : picks.Where(p => p.Track is not null))
        {
            _timeline.Remove(pick.Track!.Keys, pick.At);
        }

        return picks;
    }

    private static List<string> Titles(IEnumerable<HourPick> picks) =>
        [.. picks.Where(p => p.Track is not null).Select(p => p.Track!.Keys.Title)];

    private static DateTime Paris(DateTimeOffset at) =>
        TimeZoneInfo.ConvertTime(at, TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris")).DateTime;

    private static DateTimeOffset At(string text) =>
        DateTimeOffset.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
}
