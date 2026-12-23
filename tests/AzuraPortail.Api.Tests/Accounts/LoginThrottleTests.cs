using System.Net;
using AzuraPortail.Api.Accounts;
using Xunit;

namespace AzuraPortail.Api.Tests.Accounts;

public sealed class LoginThrottleTests
{
    [Fact]
    public void Address_limit_covers_a_whole_ipv6_network_and_ends_with_the_window()
    {
        var time = new TestTime();
        var throttle = new LoginThrottle(time);
        for (var i = 1; i <= LoginThrottle.MaxPerAddress; i++)
        {
            Assert.True(throttle.TryEnterAddress(IPAddress.Parse($"2001:db8:0:1::{i:x}")));
        }

        Assert.False(throttle.TryEnterAddress(IPAddress.Parse("2001:db8:0:1::ffff")));
        Assert.True(throttle.TryEnterAddress(IPAddress.Parse("2001:db8:0:2::1")));

        time.Now += LoginThrottle.Window;
        Assert.True(throttle.TryEnterAddress(IPAddress.Parse("2001:db8:0:1::ffff")));
    }

    [Fact]
    public void Success_resets_the_account()
    {
        var throttle = new LoginThrottle(new TestTime());
        for (var i = 0; i < LoginThrottle.MaxPerAccount; i++)
        {
            Assert.True(throttle.TryEnterAccount("a@example.test"));
        }

        Assert.False(throttle.TryEnterAccount("a@example.test"));
        throttle.Reset("a@example.test");
        Assert.True(throttle.TryEnterAccount("a@example.test"));
    }
}
