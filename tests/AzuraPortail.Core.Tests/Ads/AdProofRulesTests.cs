using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Archive;
using Xunit;

namespace AzuraPortail.Core.Tests.Ads;

public sealed class AdProofRulesTests
{
    private static readonly DateTimeOffset _start = new(2026, 6, 10, 5, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(12, true, 11)]
    [InlineData(1, true, 0)]
    [InlineData(0, true, null)]
    [InlineData(12, false, 12)]
    [InlineData(0, false, 0)]
    [InlineData(null, true, null)]
    public void Listeners_never_count_the_recorder(int? counted, bool recording, int? expected) =>
        Assert.Equal(expected, AdProofRules.Listeners(counted, recording));

    [Fact]
    public void A_live_airing_takes_the_nearest_reading_of_the_live_stream()
    {
        int? Count(params (int At, int Listeners, bool Live)[] readings) => AdProofRules.Nearest(
            readings.Select(r => new ListenerReading(_start.AddSeconds(r.At), r.Listeners, r.Live)),
            _start,
            _start.AddSeconds(30)) is { IsLive: true } found
                ? found.Listeners
                : null;

        Assert.Equal(20, Count((-30, 10, true), (20, 20, true), (50, 30, true)));
        Assert.Equal(10, Count((-60, 10, true)));
        Assert.Null(Count((-61, 10, true), (91, 10, true))); // Trop loin.
        Assert.Null(Count((15, 10, false), (45, 30, true))); // Pas de direct sur le flux à ce moment.
        Assert.Null(Count());
    }

    [Theory]
    [InlineData(ArchiveGapCause.Stopped, -10, 40, false)]
    [InlineData(ArchiveGapCause.Stream, -10, null, false)]
    [InlineData(ArchiveGapCause.Stream, 5, 40, true)] // Une partie du passage seulement : déjà compté.
    [InlineData(ArchiveGapCause.Fallback, -10, 40, true)] // La connexion est gardée.
    [InlineData(ArchiveGapCause.Disk, -10, 40, true)] // Disque plein : connecté sans écrire.
    public void The_recorder_is_away_only_for_a_whole_airing(string cause, int from, int? to, bool listening) =>
        Assert.Equal(listening, AdProofRules.IsRecorderListening(
            [new(_start.AddSeconds(from), to is { } end ? _start.AddSeconds(end) : null, cause)],
            _start,
            _start.AddSeconds(30)));
}
