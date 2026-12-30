using System.Globalization;
using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Plays;
using AzuraPortail.Core.Recordings;
using AzuraPortail.Core.Time;
using Xunit;

namespace AzuraPortail.Core.Tests.Recordings;

/// <summary>PAD-04 et PAD-05 : placement aux coupures, preuve par partie, titres déclarés. Créneau d'une heure.</summary>
public sealed class RecordingAiringTests
{
    private static readonly DateTimeOffset _start = new(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset _end = _start.AddHours(1);

    private static DateTimeOffset At(double minutes) => _start.AddMinutes(minutes);

    private static AiringPart Part(int minutes, bool cut = true) => new(TimeSpan.FromMinutes(minutes), cut);

    private static AiringScreen Screen(double due, int tolerance = 15, bool isAd = true, int seconds = 60) => new(
        Guid.NewGuid(), isAd, At(due), At(due - tolerance), At(due + tolerance), TimeSpan.FromSeconds(seconds));

    private static AiringPlan Make(AiringPart[] parts, params AiringScreen[] screens) =>
        AiringPlan.Make(parts, _start, _end, screens);

    [Theory]
    [InlineData(24, 0)] // Quatre minutes avant son heure.
    [InlineData(17, 0)] // Trois minutes après son heure.
    [InlineData(31, 1)]
    [InlineData(3, -1)] // Juste avant la première partie.
    [InlineData(55, 2)] // Après la dernière.
    public void A_screen_goes_to_the_nearest_break_before_or_after(int due, int after)
    {
        var plan = Make([Part(20), Part(20), Part(18)], Screen(due));

        Assert.Equal(after, Assert.Single(plan.Breaks).After);
        Assert.Empty(plan.Unplaced);
    }

    [Fact]
    public void Joints_without_a_break_take_nothing_and_a_far_screen_is_unplaced()
    {
        var screen = Screen(25, tolerance: 10);
        var plan = Make([Part(20, cut: false), Part(30)], screen);

        Assert.Empty(plan.Breaks);
        Assert.Equal([screen.Id], plan.Unplaced);
        Assert.Equal([At(0), At(20)], plan.PartsAt);
    }

    [Fact]
    public void A_break_takes_one_screen_and_one_segment_and_the_next_screen_moves_on()
    {
        var (first, second, segment) = (Screen(20), Screen(22), Screen(20, isAd: false, seconds: 120));
        var plan = Make([Part(20), Part(10), Part(20)], second, segment, first);

        Assert.Equal([(0, first.Id), (0, segment.Id), (1, second.Id)], plan.Breaks.Select(b => (b.After, b.ItemId)));
        // Vingt minutes, un écran d'une minute, une chronique de deux, dix minutes, un écran.
        Assert.Equal([At(0), At(23), At(34)], plan.PartsAt);
        Assert.Equal(At(54), plan.EndsAt);
    }

    [Fact]
    public void Edges_take_every_screen_that_can_reach_them()
    {
        var plan = Make([Part(50, cut: false)], Screen(2), Screen(4), Screen(50), Screen(51.5));

        Assert.Equal([-1, -1, 0, 0], plan.Breaks.Select(b => b.After));
    }

    [Fact]
    public void The_part_on_air_ends_and_the_next_ones_do_not_start_after_the_slot()
    {
        var plan = Make([Part(40), Part(30), Part(10)], Screen(41));

        Assert.Equal([At(0), At(41), null], plan.PartsAt);
        Assert.Equal(At(71), plan.EndsAt);
    }

    [Fact]
    public void A_screen_pushes_the_last_part_out_of_the_slot()
    {
        Assert.NotNull(Make([Part(30), Part(29), Part(5)]).PartsAt[2]);
        Assert.Null(Make([Part(30), Part(29), Part(5)], Screen(30)).PartsAt[2]);
    }

    [Fact]
    public void A_forbidden_range_keeps_a_screen_from_going_early()
    {
        var screen = Screen(24) with { EarliestAt = At(22), LatestAt = At(39) };
        var plan = Make([Part(20), Part(18), Part(10)], screen);

        // La coupure de 20 min est plus proche, mais avant l'heure permise.
        Assert.Equal((1, At(22)), plan.Breaks.Select(b => (b.After, b.NotBefore)).Single());
    }

    [Fact]
    public void A_screen_delayed_past_its_limit_by_another_is_given_up()
    {
        var early = Screen(20, tolerance: 1, isAd: false);
        var late = Screen(19.5, tolerance: 10, seconds: 120);
        var plan = Make([Part(20), Part(20)], early, late);

        Assert.Equal([late.Id], plan.Breaks.Select(b => b.ItemId));
        Assert.Equal([early.Id], plan.Unplaced);
    }

    [Fact]
    public void A_screen_due_after_the_show_keeps_its_own_time()
    {
        var plan = Make([Part(20)], Screen(30));

        Assert.Empty(plan.Breaks);
        Assert.Empty(plan.Unplaced);
    }

    [Theory]
    [InlineData(5.0, 5.0)]
    [InlineData(9.5, 9.5)]
    [InlineData(12.0, 14.0)] // Après deux minutes d'urgence.
    [InlineData(20.0, null)] // La partie s'est arrêtée avant.
    public void A_declared_title_follows_what_was_really_aired(double offset, double? expected) =>
        Assert.Equal(
            expected is { } minutes ? At(minutes) : null,
            DeclaredTrack.At([(At(12), At(20)), (At(0), At(10))], TimeSpan.FromMinutes(offset)));

    [Theory]
    [InlineData("2026-06-11T14:10:00Z", 15, "2026-06-11T13:55:00Z")] // Autant que sa tolérance.
    [InlineData("2026-06-11T14:10:00Z", 0, "2026-06-11T14:10:00Z")]
    [InlineData("2026-06-11T10:05:00Z", 15, "2026-06-11T10:00:00Z")] // Interdit jusqu'à midi à Paris.
    [InlineData("2026-06-10T22:05:00Z", 15, "2026-06-10T22:00:00Z")] // Jamais la veille.
    [InlineData("2026-10-25T11:05:00Z", 15, "2026-10-25T11:00:00Z")] // Midi, passé à l'heure d'hiver.
    public void A_screen_goes_early_within_its_tolerance_and_the_rules(string due, int tolerance, string expected)
    {
        var dueAt = DateTimeOffset.Parse(due, CultureInfo.InvariantCulture);

        Assert.Equal(
            DateTimeOffset.Parse(expected, CultureInfo.InvariantCulture),
            AdBreakRules.EarliestAt(
                [new(0b111_1111, new(7, 0), new(12, 0))], dueAt, dueAt.AddMinutes(tolerance),
                StationClock.TryCreate("Europe/Paris", TimeProvider.System)!));
    }

    private static readonly Guid _strict = Guid.NewGuid();

    private static PlayoutItem Item(params int[] minutes)
    {
        var item = new PlayoutItem
        {
            StationId = Guid.Empty,
            Source = PlayoutSource.Show,
            Label = "Matinale",
            DueAt = _start,
            WindowEnd = _end,
            Mode = PlayoutMode.Soft,
            Priority = 30,
            Airing = new([], [], _end, []),
        };
        item.Media.AddRange(minutes.Select((m, i) =>
            new PlayoutItemMedia { Position = i, MediaRef = $"p{i}", Title = $"P{i}", DurationMs = m * 60_000 }));
        return item;
    }

    private static Play Play(PlayoutItem item, double from, double to, int position, Guid? by = null) => new()
    {
        StationId = Guid.Empty,
        EventId = $"h24:{from}",
        Origin = PlayOrigin.H24,
        StartedAt = At(from),
        EndedAt = At(to),
        MediaRef = $"p{position}",
        PlanItemId = by == Guid.Empty ? null : by ?? item.Id,
        MediaPosition = by is null ? position : null,
    };

    private static ItemProof Judge(PlayoutItem item, params Play[] plays) =>
        PlayoutProof.Judge(item, plays, new HashSet<Guid> { _strict });

    [Fact]
    public void Every_part_must_be_proven()
    {
        var item = Item(30, 25);

        Assert.Equal(PlayoutStatus.Aired, Judge(item, Play(item, 0, 30, 0), Play(item, 31, 56, 1)).Status);
        Assert.Equal(PlayoutStatus.Missed, Judge(item).Status);
        var proof = Judge(item, Play(item, 0, 30, 0));
        Assert.Equal((PlayoutStatus.Partial, PlayoutStatus.Missed), (proof.Status, proof.Sounds[1].Status));
    }

    [Fact]
    public void Parts_the_slot_left_out_are_cancelled_and_the_show_is_partial()
    {
        var item = Item(40, 30, 10);
        var proof = Judge(item, Play(item, 0, 40, 0), Play(item, 40, 70, 1));

        Assert.Equal(PlayoutStatus.Partial, proof.Status);
        Assert.Equal([PlayoutStatus.Aired, PlayoutStatus.Aired, PlayoutStatus.Cancelled], proof.Sounds.Select(s => s.Status));
    }

    [Fact]
    public void A_part_cut_by_an_urgent_item_keeps_both_pieces()
    {
        var item = Item(20);
        Play[] plays = [Play(item, 0, 5, 0), Play(item, 5, 7, 0, _strict), Play(item, 7, 22, 0, Guid.Empty)]; // Repris sans repère du plan.

        Assert.Equal(PlayoutStatus.Aired, Judge(item, plays).Status);
        var pieces = PlayoutProof.Pieces(item, plays, new HashSet<Guid> { _strict });
        Assert.Equal([At(0), At(7)], pieces[0].Select(p => p.StartedAt));
    }

    [Fact]
    public void The_slot_is_full_even_if_its_last_part_was_cut_in_two()
    {
        var item = Item(50, 10);
        var proof = Judge(
            item, Play(item, 0, 10, 0), Play(item, 10, 20, 0, _strict), Play(item, 20, 60, 0, Guid.Empty));

        Assert.Equal([PlayoutStatus.Aired, PlayoutStatus.Cancelled], proof.Sounds.Select(s => s.Status));
    }

    [Fact]
    public void A_part_heard_twice_keeps_its_longest_play()
    {
        var item = Item(20);
        var pieces = PlayoutProof.Pieces(
            item, [Play(item, 0, 5, 0), Play(item, 6, 26, 0)], new HashSet<Guid>());

        Assert.Equal([At(6)], pieces[0].Select(p => p.StartedAt));
    }

    [Fact]
    public void Only_parts_from_the_portal_make_a_recorded_show()
    {
        var plan = new AiringPlan([], [_start], _end, []);
        var part = new PlayoutSound("m", "P", null, TimeSpan.FromMinutes(5), Guid.NewGuid());
        PlayoutRequest Request(PlayoutSound sound, AiringPlan? airing) => new(
            PlayoutSource.Show, "Matinale", _start, _end, PlayoutMode.Soft, [sound], RecordingId: Guid.NewGuid(), Airing: airing);

        Assert.Null(PlayoutRules.Check(Request(part, plan), _start.AddHours(-1)));
        Assert.NotNull(PlayoutRules.Check(Request(part with { AudioVersionId = null }, plan), _start.AddHours(-1)));
        Assert.NotNull(PlayoutRules.Check(Request(part, null), _start.AddHours(-1)));
    }
}
