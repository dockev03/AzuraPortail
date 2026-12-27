using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace AzuraPortail.Api.Tests;

public sealed class SecurityHeadersTests
{
    [Theory]
    [InlineData("/")]
    [InlineData("/health")]
    [InlineData("/api/session")]
    [InlineData("/api/inconnue")]
    public async Task Every_answer_carries_the_security_headers(string path)
    {
        await using var factory = new PortalFactory("Host=127.0.0.1;Port=1;Username=nobody");
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://portail.example"),
        });

        var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        var headers = response.Headers;
        var policy = Assert.Single(headers.GetValues("Content-Security-Policy"));
        Assert.Contains("default-src 'self'", policy, StringComparison.Ordinal);
        Assert.Contains("frame-ancestors 'none'", policy, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe-eval", policy, StringComparison.Ordinal);
        Assert.Equal("nosniff", Assert.Single(headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("DENY", Assert.Single(headers.GetValues("X-Frame-Options")));
        Assert.Equal("same-origin", Assert.Single(headers.GetValues("Referrer-Policy")));
        Assert.Equal("max-age=31536000", Assert.Single(headers.GetValues("Strict-Transport-Security")));
    }

    [Fact]
    public void Only_the_inline_scripts_of_the_page_are_admitted()
    {
        var policy = SecurityHeaders.ContentPolicy(
            "<script src=\"/appearance.js\"></script><body><script>go()</script></body>");

        // Empreinte SHA-256 de « go() ».
        var scripts = policy.Split("; ").Single(part => part.StartsWith("script-src", StringComparison.Ordinal));
        Assert.Equal(2, scripts.Split(' ').Length - 1);
        Assert.Contains("'sha256-", scripts, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe-inline", scripts, StringComparison.Ordinal);
    }
}
