using AzuraPortail.Core.Rundowns;
using AzuraPortail.Core.Time;
using Xunit;

namespace AzuraPortail.Core.Tests.Rundowns;

public sealed class RundownRulesTests
{
    private static readonly DateTimeOffset _start = new(2026, 6, 10, 5, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Lines_follow_each_other_and_the_end_is_compared_with_the_slot()
    {
        var timing = RundownRules.Compute(_start, _start.AddMinutes(10), [new(240), new(300), new(120)]);

        Assert.Equal([0, 4, 9], timing.Lines.Select(l => (int)(l.Start - _start).TotalMinutes));
        Assert.Equal(60, timing.DriftSeconds);
        Assert.All(timing.Lines, l => Assert.Null(l.DriftSeconds));
    }

    [Fact]
    public void Fixed_time_waits_when_early_and_says_how_late_it_is()
    {
        var timing = RundownRules.Compute(
            _start, _start.AddMinutes(10),
            [new(60), new(300, Fixed: _start.AddMinutes(3)), new(0, Fixed: _start.AddMinutes(5))]);

        // Deux minutes d'avance : la ligne attend son heure.
        Assert.Equal((-120, _start.AddMinutes(3)), (timing.Lines[1].DriftSeconds, timing.Lines[1].Start));

        // Trois minutes de retard : elle suit la précédente.
        Assert.Equal((180, _start.AddMinutes(8)), (timing.Lines[2].DriftSeconds, timing.Lines[2].Start));
        Assert.Equal(-120, timing.DriftSeconds);
    }

    [Fact]
    public void Screen_never_starts_before_its_time_and_warns_after_its_tolerance()
    {
        var screen = new TimedLine(30, Earliest: _start.AddMinutes(5), Latest: _start.AddMinutes(10));

        var early = RundownRules.Compute(_start, _start, [new(60), screen]).Lines[1];
        var late = RundownRules.Compute(_start, _start, [new(660), screen]).Lines[1];

        Assert.Equal((_start.AddMinutes(5), false), (early.Start, early.TooLate));
        Assert.Equal((_start.AddMinutes(11), true), (late.Start, late.TooLate));
    }

    [Fact]
    public void Screen_takes_the_first_joint_from_its_time_unless_that_is_too_late()
    {
        TimedLine[] lines = [new(240), new(300), new(1200)];
        int At(int due, int latest) =>
            RundownRules.InsertionIndex(_start, lines, _start.AddMinutes(due), _start.AddMinutes(latest));

        Assert.Equal(0, At(0, 10));
        Assert.Equal(1, At(2, 10));
        Assert.Equal(2, At(5, 10));

        // La jointure suivante est à 29 min : l'écran passe avant la longue ligne et attend son heure.
        Assert.Equal(2, At(15, 20));
        Assert.Equal(3, At(60, 70));
        Assert.Equal(0, RundownRules.InsertionIndex(_start, [], _start.AddHours(1), _start.AddHours(2)));
    }

    [Theory]
    [InlineData("2026-03-29", 3600)] // Une heure de moins : 1h-4h ne dure que deux heures.
    [InlineData("2026-10-25", -3600)] // Une heure de plus.
    public void Clock_changes_are_counted_in_real_time(string day, int drift)
    {
        var clock = StationClock.TryCreate("Europe/Paris", TimeProvider.System)!;
        var date = DateOnly.Parse(day, System.Globalization.CultureInfo.InvariantCulture);
        var (start, end) = (clock.Resolve(date, new(1, 0)).Utc, clock.Resolve(date, new(4, 0)).Utc);

        var timing = RundownRules.Compute(start, end, [new(3 * 3600)]);

        Assert.Equal(drift, timing.DriftSeconds);
    }

    [Theory]
    [InlineData("mic", "Lancement", null, 0, true)]
    [InlineData("mic", "  ", null, 0, false)]
    [InlineData("title", "Titre", "Artiste", RundownRules.MaxDurationSeconds, true)]
    [InlineData("title", "Titre", null, RundownRules.MaxDurationSeconds + 1, false)]
    [InlineData("note", "Note", null, -1, false)]
    public void Content_is_bounded(string type, string label, string? artist, int duration, bool valid) =>
        Assert.Equal(valid, RundownRules.IsValidContent(type, label, artist, duration));

    [Fact]
    public void Note_is_longer_than_other_labels()
    {
        var text = new string('a', RundownRules.MaxLabelLength + 1);

        Assert.True(RundownRules.IsValidContent("note", text, null, 0));
        Assert.False(RundownRules.IsValidContent("mic", text, null, 0));
    }
}
