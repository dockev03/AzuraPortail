using AzuraPortail.Core.Segments;
using Xunit;

namespace AzuraPortail.Core.Tests.Segments;

public sealed class SegmentRulesTests
{
    private static readonly TimeSpan _duration = TimeSpan.FromMinutes(2);

    private static DateTimeOffset At(int hour, int minute, int second = 0) =>
        new(2026, 6, 10, hour, minute, second, TimeSpan.Zero);

    private static BusyTime Busy(DateTimeOffset start, int seconds) =>
        new("x", start, TimeSpan.FromSeconds(seconds));

    [Fact]
    public void Touching_times_are_not_a_conflict()
    {
        BusyTime[] busy = [Busy(At(10, 0), 120), Busy(At(10, 4), 60)];

        Assert.Empty(SegmentRules.Conflicts(busy, At(10, 2), _duration));
        Assert.Single(SegmentRules.Conflicts(busy, At(10, 1, 59), _duration));
    }

    [Fact]
    public void Nearest_free_times_are_whole_minutes_outside_what_is_busy()
    {
        BusyTime[] busy = [Busy(At(10, 0), 90), Busy(At(10, 2), 60)];

        var free = SegmentRules.FreeTimes(busy, At(10, 0), _duration, At(9, 0));

        // 10h02 est pris : après 10h00 le premier trou assez long suit le second passage.
        Assert.Equal([At(9, 58), At(10, 3)], free);
    }

    [Fact]
    public void Past_and_far_times_are_not_proposed()
    {
        BusyTime[] busy = [Busy(At(10, 0), 60), Busy(At(16, 0), 60)];

        Assert.Equal([At(10, 1)], SegmentRules.FreeTimes(busy, At(10, 0), _duration, At(9, 59)));
    }

    [Theory]
    [InlineData(null, "review")]
    [InlineData("direct", "direct")]
    public void Exception_of_a_person_wins_over_the_show(string? mine, string expected) =>
        Assert.Equal(expected, SegmentRules.ReviewModeFor(ReviewMode.Review, new ShowMemberPolicy
        {
            StationId = Guid.Empty,
            ShowId = Guid.Empty,
            UserId = Guid.Empty,
            ReviewMode = mine,
        }));

    [Fact]
    public void Slot_days_survive_the_mask()
    {
        DayOfWeek[] days = [DayOfWeek.Sunday, DayOfWeek.Monday, DayOfWeek.Saturday];
        var slot = new SegmentSlot
        {
            StationId = Guid.Empty,
            ShowId = Guid.Empty,
            Days = SegmentSlot.Mask(days),
            Time = default,
            ToleranceMinutes = 1,
            Mode = "soft",
        };

        Assert.Equal(days, slot.DayList());
    }
}
