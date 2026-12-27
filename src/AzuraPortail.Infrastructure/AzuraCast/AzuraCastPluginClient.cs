using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace AzuraPortail.Infrastructure.AzuraCast;

public sealed class AzuraCastPluginClient(HttpClient http, IOptions<AzuraCastOptions> options)
    : IAzuraCastPluginClient
{
    public const int MaxPlays = 500;

    public const int MaxWindows = 2000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    public async Task<PluginHealth> GetHealthAsync(CancellationToken cancellationToken) =>
        await ReadAsync<PluginHealth>("health", cancellationToken);

    public async Task<PluginQueue> GetQueueAsync(CancellationToken cancellationToken) =>
        await ReadAsync<PluginQueue>("queue", cancellationToken);

    public Task PutPlanAsync(BroadcastPlan plan, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Put, "plan", JsonContent.Create(plan, options: Json), cancellationToken);

    public Task PutItemAsync(PlanItem item, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Put, $"plan/items/{item.Id}", JsonContent.Create(item, options: Json), cancellationToken);

    public Task DeleteItemAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Delete, $"plan/items/{id}", null, cancellationToken);

    public async Task<PlayPage> GetPlaysAsync(string? after, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, MaxPlays);

        var query = string.Create(CultureInfo.InvariantCulture, $"plays?limit={limit}");
        if (after is not null)
        {
            query += $"&after={Uri.EscapeDataString(after)}";
        }

        return await ReadAsync<PlayPage>(query, cancellationToken);
    }

    public async Task<PluginAudience> GetAudienceAsync(
        IReadOnlyList<AudienceWindow> windows, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Url("audience"))
        {
            Content = JsonContent.Create(new AudienceRequest(windows), options: Json),
        };
        using var response = await AzuraCastHttp.SendAsync(http, request, cancellationToken);
        return await AzuraCastHttp.ReadAsync<PluginAudience>(response, Json, cancellationToken);
    }

    private string Url(string path) => string.Create(
        CultureInfo.InvariantCulture,
        $"api/station/{AzuraCastHttp.Require(options).StationId}/portail/{path}");

    private async Task SendAsync(
        HttpMethod method,
        string path,
        HttpContent? content,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, Url(path)) { Content = content };
        using var response = await AzuraCastHttp.SendAsync(http, request, cancellationToken);
    }

    private async Task<T> ReadAsync<T>(string path, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Url(path));
        using var response = await AzuraCastHttp.SendAsync(http, request, cancellationToken);
        return await AzuraCastHttp.ReadAsync<T>(response, Json, cancellationToken);
    }
}
