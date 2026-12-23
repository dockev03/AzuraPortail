using System.Text.RegularExpressions;
using AzuraPortail.Api.Accounts;
using AzuraPortail.Core;
using AzuraPortail.Core.Access;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Api;

public static partial class ShowEndpoints
{
    public sealed record ShowRequest(string Name, string? Color = null);

    public sealed record ShowView(Guid Id, string Name, string? Color);

    public static void MapShows(this IEndpointRouteBuilder routes)
    {
        var shows = routes.MapGroup("/api/shows");

        shows.MapGet("", async (HttpContext context, PortalDbContext db, CancellationToken cancellationToken) =>
        {
            var rights = context.Features.GetRequiredFeature<SignedInUser>().Rights;
            var all = await db.Shows.AsNoTracking().OrderBy(s => s.Name).ThenBy(s => s.Id)
                .ToListAsync(cancellationToken);
            return all.Where(s => rights.CanSeeShow(s.Id)).Select(ToView).ToList();
        }).RequireActiveAccount();

        // Émission d'un autre : même réponse que si elle n'existait pas.
        shows.MapGet("/{id:guid}", async (
            Guid id,
            HttpContext context,
            PortalDbContext db,
            CancellationToken cancellationToken) =>
            context.Features.GetRequiredFeature<SignedInUser>().Rights.CanSeeShow(id)
            && await db.Shows.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, cancellationToken) is { } show
                ? Results.Ok(ToView(show))
                : NotFound()).RequireActiveAccount();

        shows.MapPost("", async (ShowRequest request, PortalDbContext db, CancellationToken cancellationToken) =>
        {
            if (!IsValid(request))
            {
                return Invalid();
            }

            var show = new Show
            {
                StationId = await db.Stations.Select(s => s.Id).SingleAsync(cancellationToken),
                Name = request.Name.Trim(),
                Color = request.Color,
            };
            db.Shows.Add(show);
            await db.SaveChangesAsync(cancellationToken);
            return Results.Created($"/api/shows/{show.Id}", ToView(show));
        }).RequireAccess(PortalAction.ManageSettings, AccessLevel.Write);

        shows.MapPut("/{id:guid}", async (
            Guid id,
            ShowRequest request,
            PortalDbContext db,
            CancellationToken cancellationToken) =>
        {
            if (!IsValid(request))
            {
                return Invalid();
            }

            if (await db.Shows.SingleOrDefaultAsync(s => s.Id == id, cancellationToken) is not { } show)
            {
                return NotFound();
            }

            show.Name = request.Name.Trim();
            show.Color = request.Color;
            await db.SaveChangesAsync(cancellationToken);
            return Results.Ok(ToView(show));
        }).RequireAccess(PortalAction.ManageSettings, AccessLevel.Write);
    }

    private static ShowView ToView(Show show) => new(show.Id, show.Name, show.Color);

    private static bool IsValid(ShowRequest request) =>
        request.Name.Trim().Length is > 0 and <= 200
        && (request.Color is null || HexColor().IsMatch(request.Color));

    private static IResult Invalid() =>
        ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest);

    private static IResult NotFound() => ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound);

    [GeneratedRegex(@"\A#[0-9A-Fa-f]{6}\z")]
    private static partial Regex HexColor();
}
