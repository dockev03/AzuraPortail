using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Billing;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Api.Billing;

/// <summary>Gestion des clés d'API par l'admin.</summary>
public static class ApiKeyEndpoints
{
    public sealed record CreateRequest(string Name);

    public sealed record ApiKeyView(
        Guid Id, string Name, bool IsRevoked, DateTimeOffset CreatedAt, DateTimeOffset? LastUsedAt);

    /// <summary>Clé montrée une seule fois.</summary>
    public sealed record CreatedView(Guid Id, string Key);

    public static void MapApiKeys(this IEndpointRouteBuilder routes)
    {
        var all = routes.MapGroup("/api/api-keys").RequireAccess(PortalAction.ManageSettings, AccessLevel.Write);
        var sensitive = all.MapGroup("").RequireRecentCode();

        all.MapGet("", async (PortalDbContext db, TimeProvider timeProvider, CancellationToken cancellationToken) =>
        {
            // Dates rendues à l'heure de la station, pas à celle du navigateur.
            var timeZone = await db.Stations.Select(s => s.TimeZone).SingleAsync(cancellationToken);
            var clock = StationClock.TryCreate(timeZone, timeProvider)
                ?? throw new InvalidOperationException("Fuseau de la station inconnu.");
            var keys = await db.ApiKeys.AsNoTracking().OrderBy(k => k.Name).ThenBy(k => k.Id)
                .ToListAsync(cancellationToken);
            return keys.Select(k => new ApiKeyView(
                k.Id,
                k.Name,
                k.RevokedAt != null,
                clock.ToLocal(k.CreatedAt),
                k.LastUsedAt is { } used ? clock.ToLocal(used) : null)).ToList();
        });

        sensitive.MapPost("", async (CreateRequest request, ApiKeys keys, CancellationToken cancellationToken) =>
        {
            if (request.Name.Trim().Length is 0 or > ApiKeys.MaxNameLength)
            {
                return ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest);
            }

            var (key, token) = await keys.CreateAsync(request.Name, cancellationToken);
            return Results.Json(new CreatedView(key.Id, token), statusCode: StatusCodes.Status201Created);
        });

        sensitive.MapDelete("/{id:guid}", async (Guid id, ApiKeys keys, CancellationToken cancellationToken) =>
            await keys.RevokeAsync(id, cancellationToken)
                ? Results.NoContent()
                : ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound));
    }
}
