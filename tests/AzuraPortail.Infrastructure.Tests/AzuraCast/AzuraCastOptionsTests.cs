using AzuraPortail.Infrastructure.AzuraCast;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests.AzuraCast;

public sealed class AzuraCastOptionsTests
{
    [Theory]
    [InlineData("https://radio.example", false, true)]
    [InlineData("http://radio.example", false, false)]
    [InlineData("http://192.168.1.20", false, false)]
    [InlineData("http://192.168.1.20", true, true)]
    [InlineData("http://127.0.0.1:8081", false, true)]
    [InlineData("http://localhost", false, true)]
    [InlineData("http://host.docker.internal:8080", false, true)]
    [InlineData("ftp://radio.example", true, false)]
    public void The_key_only_travels_in_clear_where_allowed(string address, bool allowHttp, bool accepted) =>
        Assert.Equal(accepted, new AzuraCastOptions { BaseUrl = address, AllowHttp = allowHttp }.Root is not null);
}
