using AzuraPortail.Core.Playout;
using Xunit;

namespace AzuraPortail.Core.Tests.Playout;

public sealed class StudioAlertTests
{
    private static readonly DateTimeOffset _now = new(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(60, 75, true)] // Une heure avant : encore « de dernière minute ».
    [InlineData(61, 76, false)]
    [InlineData(-5, 10, true)] // Heure passée, fenêtre encore ouverte.
    [InlineData(-20, 0, false)] // Fenêtre finie : plus rien à signaler.
    public void Change_is_last_minute_within_an_hour_and_while_the_window_is_open(
        int dueIn, int windowEndsIn, bool expected) =>
        Assert.Equal(expected, StudioAlert.IsLastMinute(
            _now.AddMinutes(dueIn), _now.AddMinutes(windowEndsIn), _now));
}
