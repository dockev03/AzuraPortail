using AzuraCastSimulator;
using AzuraPortail.Infrastructure.AzuraCast;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AzuraPortail.Infrastructure.Tests.AzuraCast;

/// <summary>Les vrais clients branchés sur le simulateur en mémoire, à une heure réglée à la main.</summary>
internal sealed class SimulatorHost : IAsyncDisposable
{
    public const string ApiKey = "cle-de-developpement";

    private readonly Factory _factory;
    private readonly ServiceProvider _services;

    public SimulatorHost(string? apiKey = ApiKey, TimeSpan? timeout = null, int chunkBytes = 1024)
    {
        _factory = new Factory(Time);
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AzuraCast:BaseUrl"] = "http://azuracast.test",
                ["AzuraCast:AllowHttp"] = "true",
                ["AzuraCast:StationId"] = "1",
                ["AzuraCast:ApiKey"] = apiKey,
            })
            .Build());
        services.AddLogging();
        services.AddAzuraCast();
        services.PostConfigure<AzuraCastOptions>(options =>
        {
            options.UploadChunkBytes = chunkBytes;
            options.Timeout = timeout ?? options.Timeout;
        });
        services.ConfigureHttpClientDefaults(http =>
            http.ConfigureAdditionalHttpMessageHandlers((handlers, _) => handlers.Add(new Redirect(_factory))));
        _services = services.BuildServiceProvider();
    }

    /// <summary>10 juin 2026, 12:00:00 UTC.</summary>
    public ManualTime Time { get; } = new();

    public IAzuraCastClient Native => _services.GetRequiredService<IAzuraCastClient>();

    public IAzuraCastPluginClient Plugin => _services.GetRequiredService<IAzuraCastPluginClient>();

    public SimStation Station => _factory.Services.GetRequiredService<SimStation>();

    public SimFailure Failure => _factory.Services.GetRequiredService<SimFailure>();

    public void Start() => Station.Write(_ => { });

    public void Advance(double seconds) => Time.Now = Time.Now.AddSeconds(seconds);

    /// <summary>Ajoute un son à la bibliothèque et rend son identifiant unique.</summary>
    public string AddSound(string name, double seconds = 30) =>
        Station.Read(station => station.Library.Add($"portail/{name}.mp3", seconds).UniqueId);

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        await _factory.DisposeAsync();
    }

    private sealed class Factory(TimeProvider time) : WebApplicationFactory<SimStation>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder.ConfigureTestServices(services => services.AddSingleton(time));
    }

    /// <summary>Envoie les requêtes au serveur de test plutôt qu'au réseau.</summary>
    private sealed class Redirect(Factory factory) : DelegatingHandler
    {
        private HttpMessageInvoker? _server;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            _server ??= new HttpMessageInvoker(factory.Server.CreateHandler());
            return _server.SendAsync(request, cancellationToken);
        }
    }
}
