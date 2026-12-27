using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Time;
using Xunit;

namespace AzuraPortail.Core.Tests.Playout;

public sealed class PlayoutRulesTests
{
    private static readonly DateTimeOffset _now = new(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);

    private static PlayoutSound Sound(string title, double seconds = 30, string? artist = "Régie") =>
        new("ref-" + title, title, artist, TimeSpan.FromSeconds(seconds));

    private static PlayoutRequest Request(params PlayoutSound[] media) =>
        new(PlayoutSource.AdBreak, "Écran", _now.AddHours(1), _now.AddHours(1).AddMinutes(15), PlayoutMode.Soft, media);

    private static PlayoutItem Item(DateTimeOffset dueAt, int seconds, string source, string mode = PlayoutMode.Soft)
    {
        var item = new PlayoutItem
        {
            StationId = Guid.Empty,
            Source = source,
            Label = source,
            DueAt = dueAt,
            WindowEnd = dueAt.AddMinutes(15),
            Mode = mode,
            Priority = PlayoutRules.PriorityOf(source, mode)!.Value,
        };
        item.Media.Add(new PlayoutItemMedia { Position = 0, MediaRef = "a", Title = "a", DurationMs = seconds * 1000 });
        return item;
    }

    [Fact]
    public void Priorities_follow_the_documented_order()
    {
        int?[] order =
        [
            PlayoutRules.PriorityOf(PlayoutSource.Clock, PlayoutMode.Strict),
            PlayoutRules.PriorityOf(PlayoutSource.AdBreak, PlayoutMode.Soft),
            PlayoutRules.PriorityOf(PlayoutSource.Segment, PlayoutMode.Soft),
            PlayoutRules.PriorityOf(PlayoutSource.Clock, PlayoutMode.Soft),
        ];

        Assert.Equal(order.OrderDescending(), order);
        Assert.Equal(4, order.Distinct().Count());
        Assert.Equal(
            PlayoutRules.PriorityOf(PlayoutSource.Segment, PlayoutMode.Soft),
            PlayoutRules.PriorityOf(PlayoutSource.Fallback, PlayoutMode.Soft));
        Assert.Null(PlayoutRules.PriorityOf("autre", PlayoutMode.Strict));
        Assert.Null(PlayoutRules.PriorityOf(PlayoutSource.Clock, "autre"));
    }

    [Fact]
    public void A_valid_request_is_accepted_and_each_mistake_has_its_code()
    {
        var valid = Request(Sound("A"), Sound("B"));
        Assert.Null(PlayoutRules.Check(valid, _now));

        Assert.Equal(PlayoutErrors.UnknownKind, PlayoutRules.Check(valid with { Source = "x" }, _now));
        Assert.Equal(PlayoutErrors.NoMedia, PlayoutRules.Check(Request(), _now));
        Assert.Equal(PlayoutErrors.InvalidMedia, PlayoutRules.Check(Request(Sound("A", 0)), _now));
        Assert.Equal(
            PlayoutErrors.InvalidWindow, PlayoutRules.Check(valid with { WindowEnd = valid.DueAt.AddSeconds(-1) }, _now));
        Assert.Equal(
            PlayoutErrors.WindowTooShort,
            PlayoutRules.Check(valid with { Mode = PlayoutMode.Strict, WindowEnd = valid.DueAt.AddSeconds(59) }, _now));
        Assert.Equal(PlayoutErrors.WindowPassed, PlayoutRules.Check(valid, valid.WindowEnd));
    }

    [Fact]
    public void A_voice_track_is_a_voice_alone_or_between_two_titles()
    {
        var voice = Sound("Voix") with { AudioVersionId = Guid.NewGuid() };
        string? Check(params PlayoutSound[] media) => PlayoutRules.Check(
            Request(media) with { Source = PlayoutSource.VoiceTrack, VoiceTrackId = Guid.NewGuid() }, _now);

        Assert.Null(Check(voice));
        Assert.Null(Check(Sound("A"), voice, Sound("B")));
        Assert.Equal(PlayoutErrors.InvalidMedia, Check(Sound("A"), voice));
        Assert.Equal(PlayoutErrors.InvalidMedia, Check(voice, Sound("A"), Sound("B")));
        Assert.Equal(PlayoutErrors.InvalidMedia, Check(Sound("A"), Sound("B"), Sound("C")));
        Assert.Equal(PlayoutErrors.InvalidMedia, Check(Sound("A"), voice, Sound("B"), Sound("C")));
    }

    [Fact]
    public void Two_identical_titles_in_a_row_are_refused_but_not_apart()
    {
        // AzuraCast n'inscrirait pas le second : il resterait sans preuve.
        Assert.Equal(
            PlayoutErrors.RepeatedTitle, PlayoutRules.Check(Request(Sound("Spot A"), Sound("spot a")), _now));
        Assert.Null(PlayoutRules.Check(Request(Sound("Spot A"), Sound("Jingle"), Sound("Spot A")), _now));
        Assert.Null(PlayoutRules.Check(Request(Sound("Spot"), Sound("Spot", artist: "Autre")), _now));
    }

    [Fact]
    public void Only_items_of_the_same_rank_that_overlap_are_in_conflict()
    {
        var item = Item(_now, 60, PlayoutSource.AdBreak);

        Assert.True(PlayoutRules.InConflict(item, Item(_now.AddSeconds(59), 60, PlayoutSource.AdBreak)));
        Assert.True(PlayoutRules.InConflict(Item(_now.AddSeconds(59), 60, PlayoutSource.AdBreak), item));
        Assert.False(PlayoutRules.InConflict(item, Item(_now.AddSeconds(60), 60, PlayoutSource.AdBreak)));
        Assert.False(PlayoutRules.InConflict(item, Item(_now, 60, PlayoutSource.Segment)));
        Assert.False(PlayoutRules.InConflict(item, item));
        Assert.True(PlayoutRules.InConflict(
            Item(_now, 60, PlayoutSource.AdBreak, PlayoutMode.Strict),
            Item(_now, 60, PlayoutSource.Segment, PlayoutMode.Strict)));
    }

    [Fact]
    public void A_slot_moved_by_the_clock_change_conflicts_with_the_one_it_joins()
    {
        // 29 mars 2026 : 2h30 n'existe pas à Paris et devient 3h.
        var clock = StationClock.TryCreate("Europe/Paris", TimeProvider.System)!;
        var date = new DateOnly(2026, 3, 29);
        var moved = Item(clock.Resolve(date, new TimeOnly(2, 30)).Utc, 60, PlayoutSource.Segment);
        var other = Item(clock.Resolve(date, new TimeOnly(3, 0)).Utc, 60, PlayoutSource.Segment);

        Assert.True(PlayoutRules.InConflict(moved, other));

        // La veille, une demi-heure les sépare.
        Assert.False(PlayoutRules.InConflict(
            Item(clock.Resolve(date.AddDays(-1), new TimeOnly(2, 30)).Utc, 60, PlayoutSource.Segment),
            Item(clock.Resolve(date.AddDays(-1), new TimeOnly(3, 0)).Utc, 60, PlayoutSource.Segment)));
    }

    [Theory]
    [InlineData(44, true, false, true)] // AntennaLive récent : il prime.
    [InlineData(45, true, false, false)] // Trop ancien : AzuraCast.
    [InlineData(44, false, true, false)]
    [InlineData(45, false, true, true)]
    public void The_studio_signal_wins_for_forty_five_seconds(int age, bool studio, bool azuraCast, bool expected)
    {
        LiveSignal[] signals =
        [
            Signal(LiveSource.AzuraCast, azuraCast, 5),
            Signal(LiveSource.Studio, studio, age),
        ];

        Assert.Equal(expected, LiveSignal.Pick(signals, _now)!.Live);
    }

    [Fact]
    public void Without_a_recent_signal_nothing_is_decided() =>
        Assert.Null(LiveSignal.Pick([Signal(LiveSource.AzuraCast, false, 45)], _now));

    private static LiveSignal Signal(string source, bool live, int age) =>
        new() { StationId = Guid.Empty, Source = source, Live = live, ReceivedAt = _now.AddSeconds(-age) };
}
