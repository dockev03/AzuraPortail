using AzuraPortail.Core.Music;
using AzuraPortail.Core.Playout;
using Xunit;

namespace AzuraPortail.Core.Tests.Playout;

public sealed class VoiceMixTests
{
    /// <summary>Titres joués 100 s et 80 s, voix de 10 s.</summary>
    [Theory]
    [InlineData(0, 0, 0, true)] // À la suite, sans baisse.
    [InlineData(6_000, 4_000, -12, true)] // Le suivant part juste à la sortie du précédent.
    [InlineData(6_000, 4_001, -12, false)] // Les deux titres se chevaucheraient.
    [InlineData(20_000, 0, -24, true)] // Voix finie avant la sortie du premier titre.
    [InlineData(20_000, 1, -12, false)]
    [InlineData(100_000, 0, -12, true)]
    [InlineData(100_001, 0, -12, false)] // Avant l'entrée du titre.
    [InlineData(-1, 0, -12, false)]
    [InlineData(0, -1, -12, false)]
    [InlineData(0, 0, -25, false)]
    [InlineData(0, 0, 1, false)]
    public void Bounds(int voiceLead, int nextLead, int duck, bool expected) =>
        Assert.Equal(expected, new VoiceMix(voiceLead, nextLead, duck).IsValidFor(100_000, 10_000, 80_000));

    [Fact]
    public void A_next_title_shorter_than_its_lead_is_refused() =>
        Assert.False(new VoiceMix(0, 5_000, -12).IsValidFor(100_000, 10_000, 4_000));

    [Theory]
    [InlineData(null, null, 100_000)]
    [InlineData(5_000, 90_000, 85_000)]
    [InlineData(90_000, 5_000, 100_000)] // En désordre : ignorés, comme AzuraCast.
    [InlineData(null, 200_000, 100_000)]
    public void Played_time_ignores_fades_and_the_next_start(int? cueIn, int? cueOut, int expected) =>
        Assert.Equal(expected, new CuePoints(cueIn, cueOut, FadeOutMs: 3_000, StartNextMs: 50_000).PlayedMs(100_000));
}
