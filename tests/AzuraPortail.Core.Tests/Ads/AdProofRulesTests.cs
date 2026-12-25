using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Archive;
using AzuraPortail.Core.Plays;
using Xunit;

namespace AzuraPortail.Core.Tests.Ads;

public sealed class AdProofRulesTests
{
    private static readonly DateTimeOffset _start = new(2026, 6, 10, 5, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(PlayOrigin.H24, 12, true, 11)]
    [InlineData(PlayOrigin.H24, 1, true, 0)]
    [InlineData(PlayOrigin.H24, 0, true, null)]
    [InlineData(PlayOrigin.H24, 12, false, 12)]
    [InlineData(PlayOrigin.H24, 0, false, 0)]
    [InlineData(PlayOrigin.H24, null, true, null)]
    [InlineData(PlayOrigin.Studio, 12, true, null)]
    public void Listeners_never_count_the_recorder(string origin, int? counted, bool recording, int? expected) =>
        Assert.Equal(expected, AdProofRules.Listeners(origin, counted, recording));

    [Theory]
    [InlineData(ArchiveGapCause.Stopped, -10, 40, false)]
    [InlineData(ArchiveGapCause.Stream, -10, null, false)]
    [InlineData(ArchiveGapCause.Stream, 5, 40, true)] // Une partie du passage seulement : déjà compté.
    [InlineData(ArchiveGapCause.Fallback, -10, 40, true)] // La connexion est gardée.
    public void The_recorder_is_away_only_for_a_whole_airing(string cause, int from, int? to, bool listening) =>
        Assert.Equal(listening, AdProofRules.IsRecorderListening(
            [new(_start.AddSeconds(from), to is { } end ? _start.AddSeconds(end) : null, cause)],
            _start,
            _start.AddSeconds(30)));
}
