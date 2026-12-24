using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Rundowns;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Rundowns;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Api;

/// <summary>Conducteur partagé (GRI-04). Les droits se contrôlent sur l'émission du créneau.</summary>
public static class RundownEndpoints
{
    public sealed record ListedSlot(RundownSlot Slot, string Show, bool CanWrite);

    public sealed record SheetView(RundownSheet Sheet, string Show, bool CanWrite, IReadOnlyList<RundownSound> Sounds);

    public sealed record AddRequest(LineContent Line, Guid? AfterId = null);

    public sealed record UpdateRequest(int Version, LineContent Line);

    public sealed record MoveRequest(Guid? AfterId = null);

    public sealed record CreatedLine(Guid Id);

    public static void MapRundowns(this IEndpointRouteBuilder routes)
    {
        var rundowns = routes.MapGroup("/api/rundowns").RequireActiveAccount();

        rundowns.MapGet("/", async (
            HttpContext context, RundownService service, PortalDbContext db, CancellationToken cancellationToken) =>
        {
            var names = await db.Shows.ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
            var slots = await service.SlotsAsync(cancellationToken);
            return slots.Where(s => Can(context, AccessLevel.Read, s.ShowId))
                .Select(s => new ListedSlot(
                    s, names.GetValueOrDefault(s.ShowId, string.Empty), Can(context, AccessLevel.Write, s.ShowId)));
        });

        rundowns.MapGet("/{date}/{blockKey:guid}", async (
            DateOnly date, Guid blockKey, HttpContext context, RundownService service, PortalDbContext db,
            CancellationToken cancellationToken) =>
        {
            var sheet = await service.SheetAsync(date, blockKey, cancellationToken);
            if (sheet is null || !Can(context, AccessLevel.Read, sheet.Slot.ShowId))
            {
                return NotFound();
            }

            var canWrite = Can(context, AccessLevel.Write, sheet.Slot.ShowId);
            var name = await db.Shows.IgnoreQueryFilters().Where(s => s.Id == sheet.Slot.ShowId)
                .Select(s => s.Name).SingleAsync(cancellationToken);
            return Results.Ok(new SheetView(
                sheet, name, canWrite, canWrite ? await service.SoundsAsync(sheet.Slot, cancellationToken) : []));
        });

        rundowns.MapPost("/{date}/{blockKey:guid}", async (
            DateOnly date, Guid blockKey, HttpContext context, RundownService service,
            CancellationToken cancellationToken) =>
            await RefuseSlotAsync(service, context, date, blockKey, cancellationToken)
                ?? Answer(await service.OpenAsync(date, blockKey, cancellationToken)));

        rundowns.MapPost("/{date}/{blockKey:guid}/lines", async (
            DateOnly date, Guid blockKey, AddRequest request, HttpContext context, RundownService service,
            CancellationToken cancellationToken) =>
        {
            if (await RefuseSlotAsync(service, context, date, blockKey, cancellationToken) is { } refusal)
            {
                return refusal;
            }

            var (error, id) = await service.AddAsync(
                date, blockKey, request.Line, request.AfterId, cancellationToken);
            return error is null ? Results.Ok(new CreatedLine(id)) : Answer(error);
        });

        var lines = rundowns.MapGroup("/lines/{id:guid}");

        lines.MapPut("/", async (
            Guid id, UpdateRequest request, HttpContext context, RundownService service,
            CancellationToken cancellationToken) =>
            await RefuseLineAsync(service, context, id, cancellationToken)
                ?? Answer(await service.UpdateAsync(
                    User(context).UserId, id, request.Version, request.Line, cancellationToken)));

        lines.MapDelete("/", async (
            Guid id, HttpContext context, RundownService service, CancellationToken cancellationToken) =>
            await RefuseLineAsync(service, context, id, cancellationToken)
                ?? Answer(await service.RemoveAsync(User(context).UserId, id, cancellationToken)));

        lines.MapPost("/restore", async (
            Guid id, HttpContext context, RundownService service, CancellationToken cancellationToken) =>
            await RefuseLineAsync(service, context, id, cancellationToken)
                ?? Answer(await service.RestoreAsync(id, cancellationToken)));

        lines.MapPost("/move", async (
            Guid id, MoveRequest request, HttpContext context, RundownService service,
            CancellationToken cancellationToken) =>
            await RefuseLineAsync(service, context, id, cancellationToken)
                ?? Answer(await service.MoveAsync(User(context).UserId, id, request.AfterId, cancellationToken)));

        lines.MapPost("/lock", async (
            Guid id, HttpContext context, RundownService service, CancellationToken cancellationToken) =>
            await RefuseLineAsync(service, context, id, cancellationToken)
                ?? Answer(await service.AcquireAsync(User(context).UserId, id, cancellationToken)));

        lines.MapDelete("/lock", async (
            Guid id, HttpContext context, RundownService service, CancellationToken cancellationToken) =>
        {
            if (await RefuseLineAsync(service, context, id, cancellationToken) is { } refusal)
            {
                return refusal;
            }

            await service.ReleaseAsync(User(context).UserId, id, cancellationToken);
            return Results.NoContent();
        });
    }

    private static SignedInUser User(HttpContext context) => context.Features.GetRequiredFeature<SignedInUser>();

    private static bool Can(HttpContext context, AccessLevel level, Guid showId) =>
        User(context).Rights.Allows(PortalAction.Rundown, level, showId);

    private static async Task<IResult?> RefuseSlotAsync(
        RundownService service, HttpContext context, DateOnly date, Guid blockKey,
        CancellationToken cancellationToken) =>
        Refusal(context, (await service.FindSlotAsync(date, blockKey, cancellationToken))?.ShowId);

    private static async Task<IResult?> RefuseLineAsync(
        RundownService service, HttpContext context, Guid id, CancellationToken cancellationToken) =>
        Refusal(context, await service.ShowOfLineAsync(id, cancellationToken));

    /// <summary>Sans droit de lecture, le conducteur n'existe pas.</summary>
    private static IResult? Refusal(HttpContext context, Guid? showId) =>
        showId is not { } id || !Can(context, AccessLevel.Read, id) ? NotFound()
        : Can(context, AccessLevel.Write, id) ? null
        : ApiErrors.Problem(StatusCodes.Status403Forbidden, ApiErrors.Forbidden);

    private static IResult NotFound() => ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound);

    private static IResult Answer(string? error) => error switch
    {
        null => Results.NoContent(),
        RundownErrors.NotFound => NotFound(),
        RundownErrors.Invalid => ApiErrors.Problem(StatusCodes.Status400BadRequest, error),
        _ => ApiErrors.Problem(StatusCodes.Status409Conflict, error),
    };
}
