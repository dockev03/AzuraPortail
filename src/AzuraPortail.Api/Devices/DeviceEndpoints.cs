using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Devices;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Devices;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Api.Devices;

/// <summary>Gestion des appareils par l'admin.</summary>
public static class DeviceEndpoints
{
    public sealed record CreateRequest(string Name, DeviceKind Kind);

    public sealed record DeviceView(
        Guid Id,
        string Name,
        DeviceKind Kind,
        string Status,
        DateTimeOffset? PairedAt,
        DateTimeOffset? LastSeenAt,
        string? Version);

    /// <summary>Code montré une seule fois.</summary>
    public sealed record CodeView(Guid Id, string Code, DateTimeOffset ExpiresAt);

    public static void MapDevices(this IEndpointRouteBuilder routes)
    {
        var all = routes.MapGroup("/api/devices").RequireAccess(PortalAction.ManageSettings, AccessLevel.Write);
        var sensitive = all.MapGroup("").RequireRecentCode();

        all.MapGet("", async (PortalDbContext db, TimeProvider timeProvider, CancellationToken cancellationToken) =>
        {
            var now = timeProvider.GetUtcNow();
            // Dates rendues à l'heure de la station, pas à celle du navigateur.
            var timeZone = await db.Stations.Select(s => s.TimeZone).SingleAsync(cancellationToken);
            var clock = StationClock.TryCreate(timeZone, timeProvider)
                ?? throw new InvalidOperationException("Fuseau de la station inconnu.");
            var devices = await db.Devices.AsNoTracking()
                .OrderBy(d => d.Name).ThenBy(d => d.Id)
                .ToListAsync(cancellationToken);
            return devices.Select(d => ToView(d, now, clock)).ToList();
        });

        sensitive.MapPost("", async (
            CreateRequest request,
            DeviceRegistry registry,
            CancellationToken cancellationToken) =>
        {
            if (request.Name.Trim().Length is 0 or > DeviceRegistry.MaxNameLength)
            {
                return ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest);
            }

            var (device, code) = await registry.CreateAsync(request.Name, request.Kind, cancellationToken);
            return Results.Json(
                new CodeView(device.Id, code, device.CodeExpiresAt!.Value),
                statusCode: StatusCodes.Status201Created);
        });

        sensitive.MapDelete("/{id:guid}", async (
            Guid id,
            DeviceRegistry registry,
            CancellationToken cancellationToken) =>
            await registry.RevokeAsync(id, cancellationToken)
                ? Results.NoContent()
                : ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound));
    }

    private static DeviceView ToView(Device device, DateTimeOffset now, StationClock clock) => new(
        device.Id,
        device.Name,
        device.Kind,
        device switch
        {
            { RevokedAt: not null } => "revoked",
            { PairedAt: not null } => "paired",
            _ when device.CodeExpiresAt > now => "pending",
            _ => "expired",
        },
        device.PairedAt is { } pairedAt ? clock.ToLocal(pairedAt) : null,
        device.LastSeenAt is { } seenAt ? clock.ToLocal(seenAt) : null,
        device.Version);
}
