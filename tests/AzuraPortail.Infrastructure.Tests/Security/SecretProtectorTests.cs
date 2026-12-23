using System.Security.Cryptography;
using AzuraPortail.Infrastructure.Security;
using Microsoft.Extensions.Options;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests.Security;

public sealed class SecretProtectorTests
{
    private static readonly byte[] _plain = "lien secret"u8.ToArray();

    [Fact]
    public void Round_trip_never_gives_the_same_bytes_twice()
    {
        var protector = Protector(1);

        var first = protector.Protect(_plain, "a");
        var second = protector.Protect(_plain, "a");

        Assert.NotEqual(first, second);
        Assert.Equal(_plain, protector.Unprotect(first, "a"));
    }

    [Fact]
    public void Another_key_context_or_content_is_refused()
    {
        var data = Protector(1).Protect(_plain, "a");
        var altered = data.ToArray();
        altered[^1] ^= 1;

        Assert.ThrowsAny<CryptographicException>(() => Protector(2).Unprotect(data, "a"));
        Assert.ThrowsAny<CryptographicException>(() => Protector(1).Unprotect(data, "b"));
        Assert.ThrowsAny<CryptographicException>(() => Protector(1).Unprotect(altered, "a"));
        Assert.ThrowsAny<CryptographicException>(() => Protector(1).Unprotect([1, 2, 3], "a"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("pas du base64")]
    [InlineData("dHJvcCBjb3VydA==")]
    public void Missing_or_short_key_is_refused(string? key) =>
        Assert.Throws<InvalidOperationException>(
            () => new SecretProtector(Options.Create(new PortalOptions { SecretKey = key })));

    private static SecretProtector Protector(byte seed) => new(Options.Create(new PortalOptions
    {
        SecretKey = Convert.ToBase64String([.. Enumerable.Repeat(seed, 32)]),
    }));
}
