using AzuraPortail.Core.Ads;
using Xunit;

namespace AzuraPortail.Core.Tests.Ads;

public sealed class AdAiringTests
{
    [Theory]
    [InlineData(30_000, 30_000, 95, true)]
    [InlineData(27_500, 30_000, 95, true)] // 28,5 s avec l'arrondi : exactement 95 %.
    [InlineData(27_499, 30_000, 95, false)]
    [InlineData(9_000, 10_000, 95, true)] // Un spot entier peut être lu une seconde trop court.
    [InlineData(8_000, 10_000, 95, false)] // Accepté par l'ADR-27, pas pour un spot.
    [InlineData(29_000, 30_000, 100, true)]
    [InlineData(0, 1_000, 50, false)] // Rien d'entendu ne compte jamais.
    public void An_airing_counts_from_the_threshold(int playedMs, int durationMs, int percent, bool expected) =>
        Assert.Equal(expected, AdAiring.Counts(playedMs, durationMs, percent));
}
