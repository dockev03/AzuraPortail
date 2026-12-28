using AzuraPortail.Core.Music;
using AzuraPortail.Core.Playout;
using Xunit;

namespace AzuraPortail.Core.Tests.Music;

/// <summary>VT-06 et VT-07 : règles de la liste préparée, sans la base.</summary>
public sealed class PreparedShowTests
{
    private static readonly DateTimeOffset _start = new(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(1, 0, true)]
    [InlineData(1, 7, true)]
    [InlineData(1, 8, false)] // Au-delà de 7 jours.
    [InlineData(0, 0, false)] // Déjà commencé.
    public void A_show_is_prepared_up_to_seven_days_ahead(int minutesAhead, int days, bool expected)
    {
        var today = new DateOnly(2026, 6, 10);
        Assert.Equal(expected, PreparedShow.CanPrepare(
            today.AddDays(days), _start.AddMinutes(minutesAhead), today, _start));
    }

    [Fact]
    public void A_voice_needs_a_title_on_each_side()
    {
        var (a, v, b) = (Title(), Voice(), Title());
        Assert.True(PreparedList.IsBetweenTitles([a, v, b], v.Id));
        Assert.False(PreparedList.IsBetweenTitles([v, a, b], v.Id));
        Assert.False(PreparedList.IsBetweenTitles([a, v], v.Id));
        Assert.False(PreparedList.IsBetweenTitles([a, v, Voice(), b], v.Id));
        Assert.False(PreparedList.IsBetweenTitles([a, v, new() { Position = 0, Gap = ClockGap.NoTrack }], v.Id));
    }

    [Fact]
    public void Moving_a_title_leaves_the_voices_in_place()
    {
        var (a, v, b) = (Title(), Voice(), Title());
        var (first, second) = (a.TrackId, b.TrackId);
        List<PreparedItem> items = [a, v, b];

        Assert.True(PreparedList.Move(items, a.Id, 1));
        Assert.Equal([a, v, b], items);
        Assert.Equal((second, first), (a.TrackId, b.TrackId));
        Assert.Equal((second, first), PreparedList.Neighbours(items)[v.Id]);
        Assert.False(PreparedList.Move(items, a.Id, -1));
        Assert.False(PreparedList.Move(items, b.Id, 1));
        Assert.False(PreparedList.Move(items, v.Id, 1));
        Assert.False(PreparedList.Move(items, a.Id, 2));
    }

    [Fact]
    public void Times_follow_titles_interruptions_and_overlapping_voices()
    {
        var (a, v, b, c) = (Title(), Voice(), Title(), Title());
        v.Mix = new VoiceMix(10_000, 5_000, -12);
        var aired = new[] { a, b, c }.ToDictionary(i => i.TrackId!.Value, _ => 200_000);

        var times = PreparedList.Times(
            [a, v, b, c], _start, aired, [new(_start.AddSeconds(30), TimeSpan.FromSeconds(60))]);

        // L'écran attend la fin du premier titre ; la voix commence 10 s avant cette fin.
        Assert.Equal(
            [_start, _start.AddSeconds(190), _start.AddSeconds(275), _start.AddSeconds(475)],
            [times[0], times[1], times[2], times[3]]);
    }

    [Theory]
    // Fin chantée à 190 s sur 200, intro de 8 s, voix de 30 s.
    [InlineData(190_000, 8_000, 30_000, 10_000, 8_000)]
    // Sans repère : à la suite.
    [InlineData(null, null, 30_000, 0, 0)]
    // Voix courte : le titre suivant ne chevauche jamais le précédent.
    [InlineData(150_000, 20_000, 30_000, 50_000, 0)]
    public void The_default_mix_follows_the_cue_points(int? outro, int? intro, int voice, int lead, int next)
    {
        var mix = VoiceMix.FromCues(
            new(OutroStartMs: outro), 200_000, new(IntroEndMs: intro), 200_000, voice);

        Assert.Equal(new VoiceMix(lead, next, VoiceMix.DefaultDuckDb), mix);
        Assert.True(mix.IsValidFor(200_000, voice, 200_000));
    }

    private static PreparedItem Title() => new() { Position = 0, TrackId = Guid.CreateVersion7() };

    private static PreparedItem Voice() => new() { Position = 0, SoundId = Guid.CreateVersion7(), VoiceMs = 30_000 };
}
