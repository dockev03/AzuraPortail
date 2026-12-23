using AzuraPortail.Core.Access;
using Xunit;

namespace AzuraPortail.Core.Tests.Access;

public sealed class EffectiveRightsTests
{
    private readonly Guid _show = Guid.NewGuid();
    private readonly Guid _otherShow = Guid.NewGuid();

    [Fact]
    public void Roles_add_up_each_with_its_own_scope()
    {
        var rights = new EffectiveRights(
            [new Grant(Role.Contributor, _show), new Grant(Role.Host, _otherShow)], otpActive: false);

        Assert.True(rights.Allows(PortalAction.SubmitSegments, AccessLevel.Write, _show));
        Assert.True(rights.Allows(PortalAction.ModerateMessages, AccessLevel.Write, _otherShow));
        Assert.False(rights.Allows(PortalAction.ModerateMessages, AccessLevel.Write, _show));
    }

    [Theory]
    [InlineData(Role.Admin)]
    [InlineData(Role.StationManager)]
    public void Without_otp_a_sensitive_role_suspends_every_right(Role role)
    {
        Grant[] grants = [new(role, null), new(Role.Contributor, _show)];

        var pending = new EffectiveRights(grants, otpActive: false);

        Assert.True(pending.OtpSetupRequired);
        Assert.False(pending.CanSeeShow(_show));
        Assert.All(Enum.GetValues<PortalAction>(), action =>
            Assert.False(pending.Allows(action, AccessLevel.Read, _show)));
        Assert.True(new EffectiveRights(grants, otpActive: true).CanSeeShow(_show));
    }

    [Fact]
    public void No_role_means_no_right()
    {
        var rights = new EffectiveRights([], otpActive: true);

        Assert.False(rights.OtpSetupRequired);
        Assert.False(rights.CanSeeShow(_show));
        Assert.False(rights.Allows(PortalAction.Rundown, AccessLevel.None, _show));
    }
}
