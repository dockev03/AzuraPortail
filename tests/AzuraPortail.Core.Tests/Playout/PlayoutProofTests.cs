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

    // Enchaînement superposé (VT-05) : titres de 100 s, voix de 30 s partie 12 s avant la fin du premier, second
    // titre parti 8 s avant la fin de la voix. Lignes attendues : 88 s, 22 s, 100 s.
    private static readonly VoiceMix _mix = new(12_000, 8_000, -12);

    private ItemProof JudgeChain(VoiceMix? mix, params (int Position, int From, int To)[] lines)
    {
        var item = CreateItem(100, 30, 100);
        item.Source = PlayoutSource.VoiceTrack;
        item.Media[1] = new PlayoutItemMedia
        {
            Position = 1,
            MediaRef = "son1",
            Title = "Voix",
            DurationMs = 30_000,
            AudioVersionId = Guid.NewGuid(),
        };
        return PlayoutProof.Judge(
            item, lines.Select(l => Play(l.From, l.To, $"son{l.Position}", l.Position, item.Id)),
            new HashSet<Guid>(), mix: mix);
    }

    [Fact]
    public void A_mixed_chain_is_aired_from_its_shortened_lines()
    {
        var proof = JudgeChain(_mix, (0, 0, 88), (1, 88, 110), (2, 110, 210));

        Assert.Equal(PlayoutStatus.Aired, proof.Status);
        // La voix a continué 8 s sous le second titre.
        Assert.Equal([88, 30, 100], proof.Sounds.Select(s => s.Played.TotalSeconds));
    }

    [Fact]
    public void The_same_lines_without_a_mix_are_not_a_whole_voice() =>
        Assert.Equal(PlayoutStatus.Partial, JudgeChain(null, (0, 0, 88), (1, 88, 110), (2, 110, 210)).Status);

    [Fact]
    public void A_mix_that_could_not_be_applied_is_judged_as_three_sounds_in_a_row()
    {
        var proof = JudgeChain(_mix, (0, 0, 100), (1, 100, 130), (2, 130, 230));

        Assert.Equal(PlayoutStatus.Aired, proof.Status);
        Assert.Equal([100, 30, 100], proof.Sounds.Select(s => s.Played.TotalSeconds));
    }

    [Theory]
    [InlineData(105, 105, 205, PlayoutStatus.Partial)] // Voix écourtée, même avec un titre suivant entier.
    [InlineData(110, 115, 215, PlayoutStatus.Partial)] // Trou : le titre suivant n'a pas couvert la fin.
    [InlineData(110, 110, 114, PlayoutStatus.Partial)] // Titre suivant coupé avant la fin de la voix.
    [InlineData(109, 110, 210, PlayoutStatus.Aired)] // Arrondis du contrat.
    public void The_voice_under_the_next_song_needs_both_lines(int voiceEnd, int nextStart, int nextEnd, string voice)
    {
        var proof = JudgeChain(_mix, (0, 0, 88), (1, 88, voiceEnd), (2, nextStart, nextEnd));

        Assert.Equal(voice, proof.Sounds[1].Status);
    }

    [Fact]
    public void A_cut_voice_without_the_next_song_is_partial()
    {
        var proof = JudgeChain(_mix, (0, 0, 88), (1, 88, 109));

        Assert.Equal([PlayoutStatus.Aired, PlayoutStatus.Partial, PlayoutStatus.Missed], proof.Sounds.Select(s => s.Status));
    }

    [Fact]
    public void A_voice_starting_with_the_next_song_has_an_empty_line()
    {
        // Parler sur toute l'intro : voix et titre suivant partent ensemble à la fin du premier titre.
        var proof = JudgeChain(new(0, 30_000, -12), (0, 0, 100), (1, 100, 100), (2, 100, 200));

        Assert.Equal(PlayoutStatus.Aired, proof.Status);
        Assert.Equal(30, proof.Sounds[1].Played.TotalSeconds);
    }

    [Fact]
    public void A_voice_ending_before_the_first_song_keeps_its_line_until_the_next_one()
    {
        // La voix finit 10 s avant le premier titre : sa ligne court jusqu'au second.
        var proof = JudgeChain(new(40_000, 0, -12), (0, 0, 60), (1, 60, 100), (2, 100, 200));

        Assert.Equal(PlayoutStatus.Aired, proof.Status);
    }

    [Fact]
    public void A_first_song_stopped_before_the_voice_is_partial() =>
        Assert.Equal(PlayoutStatus.Partial, JudgeChain(_mix, (0, 0, 60)).Sounds[0].Status);

    // Émission préparée (VT-08) : titre, voix, titre, titre, voix, titre, titre. Chaque voix a son calage.
    private ItemProof JudgeShow(params (int Position, int From, int To)[] lines)
    {
        var item = CreateItem(100, 30, 100, 100, 20, 100, 100);
        item.Source = PlayoutSource.Show;
        foreach (var (position, mix) in new (int, VoiceMix?)[] { (1, _mix), (4, new(5_000, 10_000, -12)) })
        {
            item.Media[position] = new PlayoutItemMedia
            {
                Position = position,
                MediaRef = $"son{position}",
                Title = $"Voix {position}",
                DurationMs = item.Media[position].DurationMs,
                AudioVersionId = Guid.NewGuid(),
                Mix = mix,
            };
        }

        return PlayoutProof.Judge(
            item, lines.Select(l => Play(l.From, l.To, $"son{l.Position}", l.Position, item.Id)), new HashSet<Guid>());
    }

    [Fact]
    public void Each_voice_of_a_show_is_judged_with_its_own_mix_and_leftover_titles_are_cancelled()
    {
        var proof = JudgeShow((0, 0, 88), (1, 88, 110), (2, 110, 210), (3, 210, 305), (4, 305, 315), (5, 315, 415));

        Assert.Equal(PlayoutStatus.Aired, proof.Status);
        Assert.Equal([88, 30, 100, 95, 20, 100, 0], proof.Sounds.Select(s => s.Played.TotalSeconds));
        Assert.Equal(PlayoutStatus.Cancelled, proof.Sounds[6].Status);
    }

    [Fact]
    public void A_voice_followed_by_a_break_is_whole_from_its_own_line() =>
        // L'écran passe juste après la voix (118 à 148), puis le titre suivant sans superposition.
        Assert.Equal(PlayoutStatus.Aired, JudgeShow((0, 0, 88), (1, 88, 118), (2, 148, 248)).Sounds[1].Status);

    [Fact]
    public void A_voice_never_aired_is_missed_even_at_the_end_and_a_skipped_title_too()
    {
        var proof = JudgeShow((0, 0, 100), (3, 100, 200));

        Assert.Equal(PlayoutStatus.Partial, proof.Status);
        Assert.Equal(
            [
                PlayoutStatus.Aired, PlayoutStatus.Missed, PlayoutStatus.Missed, PlayoutStatus.Aired,
                PlayoutStatus.Missed, PlayoutStatus.Cancelled, PlayoutStatus.Cancelled,
            ],
            proof.Sounds.Select(s => s.Status));
    }

    [Fact]
    public void A_show_without_any_sound_is_missed() => Assert.Equal(PlayoutStatus.Missed, JudgeShow().Status);
}
