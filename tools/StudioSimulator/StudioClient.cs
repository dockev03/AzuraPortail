using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace AzuraPortail.StudioSimulator;

public sealed record Pairing(string Token, Guid DeviceId, string Name, string Kind);

public sealed record Hello(string Version, DateTimeOffset ServerTime, string StationName);

/// <summary>Erreur du portail : statut HTTP et <c>code</c> stable du ProblemDetails.</summary>
public sealed class StudioApiException(HttpStatusCode status, string code)
    : Exception($"{(int)status} {code}")
{
    public HttpStatusCode Status => status;

    public string Code => code;
}

/// <summary>
/// Faux appareil du studio, AntennaLive ou encodeur : le type est fixé par le code d'association.
/// Toujours à l'initiative de l'appareil (docs/api/studio-v1.openapi.json). Les routes marquées
/// « à venir » seront ajoutées avec leur étape.
/// </summary>
public sealed class StudioClient(HttpClient http)
{
    private const string Prefix = "api/studio/v1/";

    private string? _token;

    public async Task<Pairing> PairAsync(string code, string version, CancellationToken cancellationToken)
    {
        using var response = await http.PostAsJsonAsync(Prefix + "pair", new { code, version }, cancellationToken);
        var pairing = await ReadAsync<Pairing>(response, cancellationToken);
        _token = pairing.Token;
        return pairing;
    }

    public async Task<Hello> HelloAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Prefix + "hello");
        request.Headers.Authorization = _token is null ? null : new AuthenticationHeaderValue("Bearer", _token);
        using var response = await http.SendAsync(request, cancellationToken);
        return await ReadAsync<Hello>(response, cancellationToken);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            throw new StudioApiException(response.StatusCode, problem.GetProperty("code").GetString()!);
        }

        return (await response.Content.ReadFromJsonAsync<T>(cancellationToken))!;
    }
}
