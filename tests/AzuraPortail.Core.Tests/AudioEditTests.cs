using AzuraPortail.Core.Audio;
using Xunit;

namespace AzuraPortail.Core.Tests;

public sealed class AudioEditTests
{
    private const int Length = 10_000;

    private static readonly AudioEdit _edit = new(1000, 9000, [new(2000, 3000), new(5000, 5500)], 500, 1000);

    [Fact]
    public void Pieces_are_what_the_cuts_leave()
    {
        Assert.True(_edit.IsValidFor(Length));
        Assert.Equal([new(1000, 2000), new(3000, 5000), new(5500, 9000)], _edit.Pieces());
        Assert.Equal(6500, _edit.DurationMs);
    }

    [Fact]
    public void One_change_is_enough_but_none_is_refused()
    {
        var whole = new AudioEdit(0, Length, [], 0, 0);

        Assert.False(whole.IsValidFor(Length));
        Assert.True((whole with { FadeInMs = 1 }).IsValidFor(Length));
        Assert.True((whole with { StartMs = 1 }).IsValidFor(Length));
        Assert.True((whole with { EndMs = Length - 1 }).IsValidFor(Length));
        Assert.True((whole with { Cuts = [new(4000, 4001)] }).IsValidFor(Length));
    }

    public static TheoryData<AudioEdit> Refused => new(
        _edit with { StartMs = -1 },
        _edit with { EndMs = Length + 1 },
        _edit with { StartMs = 9000 },
        _edit with { Cuts = null! },
        // Hors des bornes, à l'envers, dans le désordre, qui se chevauchent, collées.
        _edit with { Cuts = [new(500, 2000)] },
        _edit with { Cuts = [new(8000, 9500)] },
        _edit with { Cuts = [new(3000, 2000)] },
        _edit with { Cuts = [new(5000, 5500), new(2000, 3000)] },
        _edit with { Cuts = [new(2000, 4000), new(3000, 5000)] },
        _edit with { Cuts = [new(2000, 3000), new(3005, 4000)] },
        // Moins d'une seconde gardée, y compris par des valeurs qui débordent.
        _edit with { Cuts = [new(1500, 8900)], FadeInMs = 0, FadeOutMs = 0 },
        _edit with { Cuts = [new(int.MinValue, int.MaxValue)] },
        _edit with { FadeInMs = -1 },
        _edit with { FadeOutMs = AudioEdit.MaxFadeMs + 1 },
        // Fondus plus longs que le son gardé.
        _edit with { FadeInMs = 4000, FadeOutMs = 4000 });

    [Theory]
    [MemberData(nameof(Refused))]
    public void Points_that_make_no_sense_are_refused(AudioEdit edit) => Assert.False(edit.IsValidFor(Length));

    [Fact]
    public void Too_many_cuts_are_refused()
    {
        AudioCut[] cuts = [.. Enumerable.Range(0, AudioEdit.MaxCuts + 1).Select(i => new AudioCut(100 + (i * 100), 150 + (i * 100)))];
        var edit = new AudioEdit(0, Length, cuts, 0, 0);

        Assert.False(edit.IsValidFor(Length));
        Assert.True((edit with { Cuts = cuts[1..] }).IsValidFor(Length));
    }
}
