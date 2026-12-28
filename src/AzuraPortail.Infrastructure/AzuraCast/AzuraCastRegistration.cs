using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AzuraPortail.Infrastructure.AzuraCast;

public static class AzuraCastRegistration
{
    public static IServiceCollection AddAzuraCast(this IServiceCollection services)
    {
        services.AddOptions<AzuraCastOptions>().Configure<IConfiguration>((options, configuration) =>
        {
            var section = configuration.GetSection(AzuraCastOptions.SectionName);
            options.BaseUrl = section[nameof(AzuraCastOptions.BaseUrl)];
            options.ApiKey = section[nameof(AzuraCastOptions.ApiKey)];
            options.StationId = int.TryParse(section[nameof(AzuraCastOptions.StationId)], out var id) ? id : 0;
        });

        services.AddHttpClient<IAzuraCastClient, AzuraCastClient>(Configure)
            .ConfigurePrimaryHttpMessageHandler(CreateHandler);
        services.AddHttpClient<IAzuraCastPluginClient, AzuraCastPluginClient>(Configure)
            .ConfigurePrimaryHttpMessageHandler(CreateHandler);
        return services;
    }

    // Aucune redirection suivie : la clé d'API partirait avec la requête.
    private static HttpMessageHandler CreateHandler() => new SocketsHttpHandler { AllowAutoRedirect = false };

    private static void Configure(IServiceProvider provider, HttpClient http)
    {
        var options = provider.GetRequiredService<IOptions<AzuraCastOptions>>().Value;
        http.Timeout = options.Timeout;

        // Configuration absente : le premier appel échoue avec « azuracast_not_configured ».
        // Adresse illisible : même traitement qu'absente, sans erreur à la construction du client.
        if (options.Root is { } root && !string.IsNullOrEmpty(options.ApiKey))
        {
            http.BaseAddress = root;
            http.DefaultRequestHeaders.Add(AzuraCastHttp.ApiKeyHeader, options.ApiKey);
        }
    }
}
