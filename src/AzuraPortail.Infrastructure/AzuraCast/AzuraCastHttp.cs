using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace AzuraPortail.Infrastructure.AzuraCast;

/// <summary>Envoi d'une requête et traduction des échecs en <see cref="AzuraCastException"/>.</summary>
internal static class AzuraCastHttp
{
    public const string ApiKeyHeader = "X-API-Key";

    public static AzuraCastOptions Require(IOptions<AzuraCastOptions> options)
    {
        var value = options.Value;
        return value is { BaseUrl.Length: > 0, ApiKey.Length: > 0, StationId: > 0 }
            ? value
            : throw new AzuraCastException(
                AzuraCastErrors.NotConfigured,
                "Liaison AzuraCast incomplète : adresse, station et clé sont nécessaires.");
    }

    public static async Task<HttpResponseMessage> SendAsync(
        HttpClient http,
        HttpRequestMessage request,
        CancellationToken cancellationToken,
        HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead)
    {
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, completion, cancellationToken);
        }
        catch (HttpRequestException exception)
        {
            throw new AzuraCastException(
                AzuraCastErrors.Unreachable, "AzuraCast est injoignable.", inner: exception);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AzuraCastException(
                AzuraCastErrors.Timeout, "AzuraCast n'a pas répondu à temps.", inner: exception);
        }

        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        using (response)
        {
            throw await ToExceptionAsync(response, cancellationToken);
        }
    }

    public static async Task<T> ReadAsync<T>(
        HttpResponseMessage response,
        JsonSerializerOptions json,
        CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(json, cancellationToken)
                ?? throw new JsonException("Réponse vide.");
        }
        catch (JsonException exception)
        {
            throw new AzuraCastException(
                AzuraCastErrors.InvalidResponse,
                "Réponse d'AzuraCast illisible.",
                response.StatusCode,
                inner: exception);
        }
    }

    private static async Task<AzuraCastException> ToExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        AzuraCastError? error = null;
        try
        {
            error = await response.Content.ReadFromJsonAsync<AzuraCastError>(
                JsonSerializerOptions.Web, cancellationToken);
        }
        catch (JsonException)
        {
            // Page d'erreur d'un intermédiaire : le statut suffit.
        }

        var code = error?.Code.ValueKind == JsonValueKind.String
            ? error.Code.GetString()!
            : response.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => AzuraCastErrors.Unauthorized,
                HttpStatusCode.NotFound => AzuraCastErrors.NotFound,
                _ => AzuraCastErrors.Rejected,
            };

        return new AzuraCastException(
            code,
            error?.Message ?? $"AzuraCast a répondu {(int)response.StatusCode}.",
            response.StatusCode,
            error?.Media);
    }
}
