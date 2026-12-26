using AzuraPortail.Core.Music;
using Xunit;

namespace AzuraPortail.Core.Tests.Music;

/// <summary>MUS-06, d'après les mesures faites sur AzuraCast 0.24.3.</summary>
public sealed class CuePointsTests
{
    private const int Length = 30_000;

    public static TheoryData<CuePoints, int> Aired => new()
    {
        { new(), 30_000 },
        { new(CueInMs: 5000, CueOutMs: 25_000, StartNextMs: 20_000), 15_000 }, // Titre B : 15 s mesurées.
        { new(CueInMs: 5000), 25_000 },
        { new(CueOutMs: 20_000), 20_000 },
        { new(FadeOutMs: 4000), 26_000 },
        { new(FadeOutMs: 4000, StartNextMs: 28_000), 26_000 },
        { new(CueInMs: 20_000, CueOutMs: 10_000), 30_000 }, // Désordre : les deux sont ignorés.
        { new(CueInMs: 40_000), 30_000 },
        { new(CueOutMs: 40_000), 30_000 },
        { new(CueInMs: 5000, StartNextMs: 2000), 25_000 },
        { new(IntroEndMs: 5000, OutroStartMs: 20_000), 30_000 },
    };

    public static TheoryData<CuePoints, bool> Validity => new()
    {
        { new(), true },
        { new(0, 30_000, 2000, 2000, 28_000, 8000, 25_000), true },
        { new(CueInMs: -1), false },
        { new(CueOutMs: 0), false }, // AzuraCast l'accepte, le titre ne passerait pas.
        { new(CueOutMs: 30_001), false },
        { new(CueInMs: 10_000, CueOutMs: 10_000), false },
        { new(CueInMs: 5000, StartNextMs: 4000), false },
        { new(CueOutMs: 25_000, StartNextMs: 26_000), false },
        { new(StartNextMs: 500), false },
        { new(FadeInMs: -1), false },
        { new(FadeOutMs: 30_001), false },
        { new(FadeInMs: 20_000, FadeOutMs: 20_000), false },
        { new(IntroEndMs: 20_000, OutroStartMs: 10_000), false },
        { new(CueInMs: 5000, IntroEndMs: 4000), false },
        { new(CueOutMs: 20_000, OutroStartMs: 21_000), false },
    };

    [Theory]
    [MemberData(nameof(Aired))]
    public void The_aired_duration_runs_from_the_entry_to_the_next_title(CuePoints points, int expected) =>
        Assert.Equal(expected, points.AiredMs(Length));

    [Theory]
    [MemberData(nameof(Validity))]
    public void Only_points_that_azuracast_would_apply_are_accepted(CuePoints points, bool valid) =>
        Assert.Equal(valid, points.IsValidFor(Length));

    [Fact]
    public void Intro_and_outro_do_not_switch_autocue_off()
    {
        Assert.False(new CuePoints(IntroEndMs: 1, OutroStartMs: 2).HasAirPoint);
        Assert.True(new CuePoints(FadeInMs: 0).HasAirPoint);
        Assert.Equal((4.5, null), (CuePoints.AutoCueGain(-18.5), CuePoints.AutoCueGain(null)));
    }
}
