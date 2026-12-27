using System.Text.RegularExpressions;
using AzuraPortail.Api.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace AzuraPortail.Api.Tests.Accounts;

/// <summary>Une route servie, lue dans l'application : une route ajoutée plus tard est testée d'office.</summary>
internal sealed record ServedRoute(string Method, string Pattern, string Path)
{
    public override string ToString() => $"{Method} {Pattern}";
}

internal static partial class RouteCatalog
{
    /// <summary>
    /// Toutes les routes qui demandent une preuve d'identité. <paramref name="refusal"/> : seulement celles
    /// dont une règle rend ce code.
    /// </summary>
    public static IReadOnlyList<ServedRoute> Protected(IServiceProvider services, string? refusal = null) =>
    [
        .. services.GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null)
            .Where(endpoint => refusal is null || endpoint.Metadata.GetOrderedMetadata<AuthorizationPolicy>()
                .SelectMany(policy => policy.Requirements)
                .OfType<AccessRequirement>()
                .Any(requirement => requirement.Refusal == refusal))
            .SelectMany(endpoint => endpoint.Metadata.GetRequiredMetadata<HttpMethodMetadata>().HttpMethods
                .Select(method => new ServedRoute(method, endpoint.RoutePattern.RawText!, Fill(endpoint.RoutePattern))))
            .OrderBy(route => route.ToString(), StringComparer.Ordinal),
    ];

    /// <summary>Adresse appelable : chaque paramètre reçoit une valeur que sa contrainte accepte.</summary>
    public static string Fill(RoutePattern pattern, Func<string, string?>? value = null) =>
        Parameter().Replace(pattern.RawText!, match =>
        {
            var name = match.Groups["name"].Value;
            return value?.Invoke(name) ?? match.Groups["constraint"].Value switch
            {
                "guid" => Guid.NewGuid().ToString(),
                "int" or "long" => "1",
                _ => "x",
            };
        });

    [GeneratedRegex(@"\{\**(?<name>\w+)(:(?<constraint>\w+)[^}]*)?\??\}")]
    private static partial Regex Parameter();
}
