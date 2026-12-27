using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Plays;
using Xunit;

namespace AzuraPortail.Core.Tests.Playout;

public sealed class PlayoutProofTests
{
    private static readonly DateTimeOffset _start = new(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid _strict = Guid.NewGuid();

    private readonly PlayoutItem _item = CreateItem(30, 20);
    private int _event;

    private static PlayoutItem CreateItem(params int[] seconds)
    {
        var item = new PlayoutItem
        {
            StationId = Guid.Empty,
            Source = PlayoutSource.AdBreak,
            Label = "Écran",
            DueAt = _start,
            WindowEnd = _start.AddMinutes(15),
            Mode = PlayoutMode.Soft,
            Priority = 80,
        };
        item.Media.AddRange(seconds.Select((s, i) =>
            new PlayoutItemMedia { Position = i, MediaRef = $"son{i}", Title = $"Son {i}", DurationMs = s * 1000 }));
        return item;
    }

    private Play Play(
        int from, int to, string? media, int? position = null, Guid? item = null,
        string origin = PlayOrigin.H24, bool live = false) => new()
        {
            StationId = Guid.Empty,
            EventId = $"{origin}:{++_event}",
            Origin = origin,
            StartedAt = _start.AddSeconds(from),
            EndedAt = _start.AddSeconds(to),
            MediaRef = media,
            PlanItemId = item ?? (position is null ? null : _item.Id),
            MediaPosition = position,
            Live = live,
        };

    private ItemProof Judge(params Play[] plays) => PlayoutProof.Judge(_item, plays, new HashSet<Guid> { _strict });

    [Fact]
    public void Every_sound_played_in_full_is_aired()
    {
        var proof = Judge(Play(0, 30, "son0", 0), Play(30, 50, "son1", 1));

        Assert.Equal(PlayoutStatus.Aired, proof.Status);
        Assert.False(proof.Interrupted);
        Assert.Equal([30, 20], proof.Sounds.Select(s => s.Played.TotalSeconds));
    }

    [Theory]
    [InlineData(28, PlayoutStatus.Aired)] // Arrondis du contrat.
    [InlineData(27, PlayoutStatus.Partial)]
    public void Two_seconds_are_tolerated(int played, string expected) =>
        Assert.Equal(expected, Judge(Play(0, played, "son0", 0), Play(30, 50, "son1", 1)).Status);

    [Fact]
    public void Nothing_in_the_journal_is_missed_and_one_sound_out_of_two_is_partial()
    {
        Assert.Equal(PlayoutStatus.Missed, Judge(Play(0, 200, "musique")).Status);

        var proof = Judge(Play(0, 30, "son0", 0));
        Assert.Equal(PlayoutStatus.Partial, proof.Status);
        Assert.Equal([PlayoutStatus.Aired, PlayoutStatus.Missed], proof.Sounds.Select(s => s.Status));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_sound_cut_by_a_strict_item_then_resumed_counts_once_in_full(bool firstPartIsLinked)
    {
        var proof = Judge(
            Play(0, 12, "son0", firstPartIsLinked ? 0 : null),
            Play(12, 20, "jingle", 0, _strict),
            Play(20, 60, "journal", 1, _strict),
            Play(60, 78, "son0", firstPartIsLinked ? null : 0),
            Play(78, 98, "son1", 1));

        Assert.Equal(PlayoutStatus.Aired, proof.Status);
        Assert.True(proof.Interrupted);
        Assert.Equal(30, proof.Sounds[0].Played.TotalSeconds);
    }

    [Fact]
    public void A_sound_cut_twice_adds_its_three_parts()
    {
        var proof = Judge(
            Play(0, 10, "son0"),
            Play(10, 20, "flash", 0, _strict),
            Play(20, 30, "son0", 0),
            Play(30, 40, "flash", 0, _strict),
            Play(40, 50, "son0"),
            Play(50, 70, "son1", 1));

        Assert.Equal(PlayoutStatus.Aired, proof.Status);
        Assert.Equal(30, proof.Sounds[0].Played.TotalSeconds);
    }

    [Fact]
    public void The_same_file_chosen_by_the_auto_dj_does_not_complete_a_cut_sound()
    {
        var proof = Judge(
            Play(0, 12, "son0", 0), Play(12, 200, "musique"), Play(200, 230, "son0"), Play(230, 250, "son1", 1));

        Assert.Equal(PlayoutStatus.Partial, proof.Status);
        Assert.Equal(12, proof.Sounds[0].Played.TotalSeconds);
    }

    [Fact]
    public void Two_cut_readings_are_not_added_and_the_best_origin_is_kept_for_each_sound()
    {
        var cut = Judge(
            Play(0, 15, "son0", 0, origin: PlayOrigin.Studio), Play(60, 75, "son0", 0, origin: PlayOrigin.Studio));
        Assert.Equal(15, cut.Sounds[0].Played.TotalSeconds);
        Assert.Equal(PlayoutStatus.Partial, cut.Sounds[0].Status);

        var mixed = Judge(
            Play(0, 5, "son0", 0),
            Play(10, 40, "son0", 0, origin: PlayOrigin.Studio),
            Play(40, 60, "son1", 1, origin: PlayOrigin.Studio));
        Assert.Equal(PlayoutStatus.Aired, mixed.Status);
        Assert.Equal(30, mixed.Sounds[0].Played.TotalSeconds);
    }

    [Fact]
    public void A_sound_covered_by_a_live_is_missed_but_a_very_short_one_is_not()
    {
        var item = CreateItem(1);
        Play Zero(bool live) => new()
        {
            StationId = Guid.Empty,
            EventId = "h24:1",
            Origin = PlayOrigin.H24,
            StartedAt = _start,
            EndedAt = _start,
            MediaRef = "son0",
            PlanItemId = item.Id,
            MediaPosition = 0,
            Live = live,
        };

        Assert.Equal(PlayoutStatus.Missed, PlayoutProof.Judge(item, [Zero(live: true)], new HashSet<Guid>()).Status);
        Assert.Equal(PlayoutStatus.Aired, PlayoutProof.Judge(item, [Zero(live: false)], new HashSet<Guid>()).Status);
    }

    [Theory]
    [InlineData(200, null, 160, PlayoutStatus.Aired)] // 80 % de la durée prévue.
    [InlineData(200, null, 150, PlayoutStatus.Partial)]
    [InlineData(200, 150, 120, PlayoutStatus.Aired)] // Repères resserrés depuis la génération.
    [InlineData(150, 200, 120, PlayoutStatus.Aired)] // Ou retirés : la plus courte des deux compte.
    public void A_clock_title_is_judged_on_the_shortest_aired_duration(
        int planned, int? today, int heard, string expected)
    {
        var item = new PlayoutItem
        {
            StationId = Guid.Empty,
            Source = PlayoutSource.Clock,
            Label = "Titre",
            DueAt = _start,
            WindowEnd = _start.AddHours(1),
            Mode = PlayoutMode.Soft,
            Priority = 20,
        };
        item.Media.Add(new() { Position = 0, MediaRef = "titre", Title = "Titre", DurationMs = planned * 1000 });

        var proof = PlayoutProof.Judge(
            item, [Play(0, heard, "titre", 0, item.Id)], new HashSet<Guid>(),
            today is { } seconds ? new Dictionary<string, int> { ["titre"] = seconds * 1000 } : null);

        Assert.Equal(expected, proof.Status);
    }

    [Theory]
    [InlineData(165, 30, PlayoutStatus.Aired)] // Les titres à 80 %, la voix en entier.
    [InlineData(165, 25, PlayoutStatus.Partial)]
    [InlineData(100, 30, PlayoutStatus.Partial)]
    public void A_chain_judges_its_titles_as_music_and_its_voice_in_full(int song, int voice, string expected)
    {
        var item = new PlayoutItem
        {
            StationId = Guid.Empty,
            Source = PlayoutSource.VoiceTrack,
            Label = "Enchaînement",
            DueAt = _start,
            WindowEnd = _start.AddMinutes(5),
            Mode = PlayoutMode.Soft,
            Priority = 40,
        };
        item.Media.Add(new() { Position = 0, MediaRef = "a", Title = "A", DurationMs = 200_000 });
        item.Media.Add(new() { Position = 1, MediaRef = "v", Title = "V", DurationMs = 30_000, AudioVersionId = Guid.NewGuid() });
        item.Media.Add(new() { Position = 2, MediaRef = "b", Title = "B", DurationMs = 200_000 });

        var proof = PlayoutProof.Judge(item,
            [
                Play(0, 200, "a", 0, item.Id), Play(200, 200 + voice, "v", 1, item.Id),
                Play(200 + voice, 200 + voice + song, "b", 2, item.Id),
            ],
            new HashSet<Guid>());

        Assert.Equal(expected, proof.Status);
    }
}
