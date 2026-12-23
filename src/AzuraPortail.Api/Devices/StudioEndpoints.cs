using System.Reflection;
using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Devices;
using AzuraPortail.Infrastructure.Devices;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Api.Devices;

/// <summary>Contrat studio-v1 : voir docs/api/studio-v1.openapi.json.</summary>
public static class StudioEndpoints
{
    /// <summary>Compteur à part : des essais d'association ne bloquent pas les connexions.</summary>
    public const string PairThrottle = "studio-pair";

    private const int MaxCodeLength = 32;

    public sealed record PairRequest(string Code, string? Version = null);

    public sealed record PairResponse(string Token, Guid DeviceId, string Name, DeviceKind Kind);

    public sealed record HelloResponse(string Version, DateTimeOffset ServerTime, string StationName);

    private static readonly string _version =
        typeof(StudioEndpoints).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion.Split('+')[0];

    public static void MapStudio(this IEndpointRouteBuilder routes)
    {
        var studio = routes.MapGroup("/api/studio/v1");

        studio.MapPost("/pair", async (
            PairRequest request,
            HttpContext context,
            [FromKeyedServices(PairThrottle)] LoginThrottle throttle,
            DeviceRegistry devices,
            CancellationToken cancellationToken) =>
        {
            if (!throttle.TryEnterAddress(context.Connection.RemoteIpAddress))
            {
                return SessionEndpoints.TooManyAttempts(context);
            }

            if (request.Code.Length > MaxCodeLength || request.Version?.Length > DeviceRegistry.MaxVersionLength)
            {
                return ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest);
            }

            return await devices.PairAsync(request.Code, request.Version, cancellationToken) is { } paired
                ? Results.Ok(new PairResponse(
                    paired.Token, paired.Device.Id, paired.Device.Name, paired.Device.Kind))
                : ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.PairingInvalid);
        }).AllowAnonymous();

        studio.MapGet("/hello", async (
            PortalDbContext db,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
            new HelloResponse(
                _version,
                timeProvider.GetUtcNow(),
                await db.Stations.Select(s => s.Name).SingleAsync(cancellationToken)))
            .RequireDevice();
    }
}
