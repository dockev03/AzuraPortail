using AzuraPortail.Core.Reports;
using Xunit;

namespace AzuraPortail.Core.Tests.Reports;

public sealed class ShowReportRulesTests
{
    private static readonly DateTimeOffset _end = new(2026, 6, 10, 6, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset At(int minutes) => _end.AddMinutes(minutes);

    [Theory]
    [InlineData(4, 0, 0, false, false)] // Trop tôt, même complet.
    [InlineData(5, 0, 0, false, true)]
    [InlineData(5, -1, 0, false, false)] // AzuraCast pas lu jusqu'à la fin.
    [InlineData(5, 0, -1, false, false)] // Studio en retard.
    [InlineData(5, 0, 0, true, false)] // Élément pas encore jugé.
    [InlineData(120, -90, -90, true, true)] // Deux heures : il part avec ce qui manque.
    [InlineData(361, 0, 0, false, false)] // Trop ancien : pas de rattrapage.
    public void A_live_report_waits_for_its_data_but_not_for_ever(
        int now, int collected, int studio, bool unjudged, bool due) =>
        Assert.Equal(due, ShowReportRules.IsDue(_end, At(now), true, At(collected), At(studio), unjudged));

    [Fact]
    public void A_recorded_show_does_not_wait_for_the_studio() =>
        Assert.True(ShowReportRules.IsDue(_end, At(5), false, At(1), null, false));

    [Fact]
    public void Talk_time_is_cut_to_the_show_and_never_counted_twice()
    {
        var window = new TimeRange(At(-60), At(0));

        var talk = ShowReportRules.Talk(
            [
                (new(At(-70), At(-50)), true), // Commence avant l'émission : 10 min.
                (new(At(-55), At(-45)), true), // Recouvre la précédente : 5 min de plus.
                (new(At(-45), At(-30)), false),
                (new(At(-10), At(10)), true), // Déborde : 10 min.
            ],
            window);

        Assert.Equal(TimeSpan.FromMinutes(25), talk.Open);
        Assert.Equal(TimeSpan.FromMinutes(40), talk.Tracked);
    }

    [Fact]
    public void Without_news_from_the_studio_nothing_is_supposed() =>
        Assert.Equal(TimeSpan.Zero, ShowReportRules.Talk([], new(At(-60), At(0))).Tracked);
}
