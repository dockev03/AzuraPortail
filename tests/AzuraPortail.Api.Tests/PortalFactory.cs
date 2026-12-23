using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AzuraPortail.Api.Tests;

internal sealed class PortalFactory(string connectionString) : WebApplicationFactory<Program>
{
    /// <summary>PostgreSQL de compose.dev.yml, ou celui désigné par TEST_POSTGRES.</summary>
    public static string ServerConnectionString =>
        Environment.GetEnvironmentVariable("TEST_POSTGRES")
        ?? "Host=127.0.0.1;Port=5432;Username=azuraportail";

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseSetting("ConnectionStrings:Portal", connectionString);
}
