using System.Net;
using AzuraPortail.Api.Accounts;
using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace AzuraPortail.Api.Tests;

public sealed class DatabaseOutageTests
{
    /// <summary>Base coupée : le site répond toujours, et aucune erreur ne dit rien de l'intérieur.</summary>
    [Fact]
    public async Task Errors_stay_silent_about_the_inside_when_the_database_is_down()
    {
        await using var unreachable = new PortalFactory("Host=127.0.0.1;Port=1;Username=nobody;Timeout=2");
        await using var factory = unreachable.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("Portal:SecretKey", Convert.ToBase64String(new byte[32]));
            builder.UseSetting("Portal:PublicUrl", "https://portail.example");
        });
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", $"{SessionAuthentication.CookieName}=jeton");

        var session = await client.GetAsync("/api/session", TestContext.Current.CancellationToken);
        var login = await client.PostAsync(
            "/api/session",
            new StringContent("""{"email":"a@example.test","password":"x"}""", null, "application/json"),
            TestContext.Current.CancellationToken);

        foreach (var response in new[] { session, login })
        {
            var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.Contains("\"code\"", body, StringComparison.Ordinal);
            Assert.DoesNotContain("Npgsql", body, StringComparison.Ordinal);
            Assert.DoesNotContain("127.0.0.1", body, StringComparison.Ordinal);
            Assert.DoesNotContain(" at ", body, StringComparison.Ordinal);
        }

        Assert.Equal(HttpStatusCode.ServiceUnavailable,
            (await client.GetAsync("/health", TestContext.Current.CancellationToken)).StatusCode);
    }
}
