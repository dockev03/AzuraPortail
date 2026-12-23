using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace AzuraPortail.Api.Tests;

public sealed class HealthTests
{
    [Fact]
    public async Task Health_is_ok_when_the_database_answers()
    {
        await using var factory = new PortalFactory($"{PortalFactory.ServerConnectionString};Database=postgres");

        var response = await factory.CreateClient().GetAsync("/health", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Health_reports_a_stable_code_when_the_database_is_down()
    {
        await using var factory = new PortalFactory("Host=127.0.0.1;Port=1;Username=nobody;Timeout=2");

        var response = await factory.CreateClient().GetAsync("/health", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("database_unavailable", await ReadCodeAsync(response));
    }

    [Fact]
    public async Task Unknown_api_route_is_a_problem_with_a_code()
    {
        await using var factory = new PortalFactory("Host=127.0.0.1;Port=1;Username=nobody");

        var response = await factory.CreateClient().GetAsync("/api/unknown", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("not_found", await ReadCodeAsync(response));
    }

    private static async Task<string?> ReadCodeAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return body.GetProperty("code").GetString();
    }
}
