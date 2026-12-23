using System.Text;
using AzuraPortail.Core.Accounts;
using Xunit;

namespace AzuraPortail.Core.Tests.Accounts;

public sealed class TotpTests
{
    // Secret et valeurs de l'annexe B de la RFC 6238, réduits à 6 chiffres.
    private static readonly byte[] _secret = Encoding.ASCII.GetBytes("12345678901234567890");

    [Theory]
    [InlineData(59, "287082")]
    [InlineData(1111111109, "081804")]
    [InlineData(1111111111, "050471")]
    [InlineData(1234567890, "005924")]
    [InlineData(2000000000, "279037")]
    [InlineData(20000000000, "353130")]
    public void Matches_the_vectors_of_the_rfc(long seconds, string expected) =>
        Assert.Equal(expected, Totp.Code(_secret, Totp.StepAt(DateTimeOffset.FromUnixTimeSeconds(seconds))));

    [Theory]
    [InlineData(-2, false)]
    [InlineData(-1, true)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void Accepts_one_step_of_clock_drift(int drift, bool accepted)
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1234567890);
        var step = Totp.StepAt(now) + drift;

        Assert.Equal(accepted ? step : null, Totp.Match(_secret, Totp.Code(_secret, step), now, lastUsedStep: 0));
    }

    [Fact]
    public void Refuses_a_used_step_and_the_ones_before()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1234567890);
        var step = Totp.StepAt(now);

        Assert.Null(Totp.Match(_secret, Totp.Code(_secret, step), now, step));
        Assert.Null(Totp.Match(_secret, Totp.Code(_secret, step - 1), now, step));
        Assert.Equal(step + 1, Totp.Match(_secret, Totp.Code(_secret, step + 1), now, step));
    }

    [Theory]
    [InlineData("")]
    [InlineData("28708")]
    [InlineData("éàü")]
    public void Refuses_a_malformed_code(string code) =>
        Assert.Null(Totp.Match(_secret, code, DateTimeOffset.FromUnixTimeSeconds(59), lastUsedStep: 0));

    [Fact]
    public void Uri_escapes_the_name_of_the_station() => Assert.Equal(
        "otpauth://totp/Radio%20%26%20Co:a%40example.test?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ"
        + "&issuer=Radio%20%26%20Co&algorithm=SHA1&digits=6&period=30",
        Totp.Uri(_secret, "Radio & Co", "a@example.test"));

    // RFC 4648, sans le remplissage.
    [Theory]
    [InlineData("", "")]
    [InlineData("f", "MY")]
    [InlineData("fo", "MZXQ")]
    [InlineData("foo", "MZXW6")]
    [InlineData("foobar", "MZXW6YTBOI")]
    public void Base32_follows_the_rfc(string text, string expected) =>
        Assert.Equal(expected, Base32.Encode(Encoding.ASCII.GetBytes(text)));

    [Fact]
    public void Blocks_longer_and_longer_from_the_fifth_failure()
    {
        var now = DateTimeOffset.UnixEpoch;
        var otp = new UserOtp { StationId = Guid.NewGuid(), UserId = Guid.NewGuid() };
        var minutes = new List<double?>();
        for (var i = 0; i < 9; i++)
        {
            otp.RecordFailure(now);
            minutes.Add((otp.BlockedUntil - now)?.TotalMinutes);
        }

        Assert.Equal([null, null, null, null, 1, 5, 15, 60, 60], minutes);
        otp.RecordSuccess();
        otp.RecordFailure(now);
        Assert.Null(otp.BlockedUntil);
    }
}
