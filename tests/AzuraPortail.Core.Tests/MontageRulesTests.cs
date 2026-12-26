using AzuraPortail.Core.Montage;
using Xunit;

namespace AzuraPortail.Core.Tests;

public sealed class MontageRulesTests
{
    private static readonly DateTimeOffset _due = new(2026, 6, 20, 16, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_deadline_must_still_be_ahead()
    {
        Assert.True(MontageRules.IsValidDue(_due, _due.AddSeconds(-1)));
        Assert.False(MontageRules.IsValidDue(_due, _due));
    }

    [Theory]
    [InlineData(MontageStatus.Open, true)]
    [InlineData(MontageStatus.Assigned, true)]
    [InlineData(MontageStatus.Returned, true)]
    [InlineData(MontageStatus.Delivered, false)]
    [InlineData(MontageStatus.Accepted, false)]
    [InlineData(MontageStatus.Cancelled, false)]
    public void Only_work_still_expected_is_late(string status, bool late)
    {
        Assert.Equal(late, MontageRules.IsOverdue(status, _due, _due));
        Assert.False(MontageRules.IsOverdue(status, _due, _due.AddSeconds(-1)));
    }
}
