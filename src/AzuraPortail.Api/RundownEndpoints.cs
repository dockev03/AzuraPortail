using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Rundowns;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Planning;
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
            HttpContext context, RundownService service, PortalDbContext db, PlanningService planning,
            CancellationToken cancellationToken) =>
        {
            var covered = await planning.SubstitutionsAsync(User(context).UserId, cancellationToken);
            var names = await db.Shows.ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
            var slots = await service.SlotsAsync(cancellationToken);
            var listed = new List<ListedSlot>();
            foreach (var slot in slots)
            {
                var replaces = !slot.Orphan && covered.Count > 0
                    && covered.Contains(await RefAsync(service, slot, cancellationToken));
                if (replaces || Can(context, AccessLevel.Read, slot.ShowId))
                {
                    listed.Add(new(
                        slot, names.GetValueOrDefault(slot.ShowId, string.Empty),
                        replaces || Can(context, AccessLevel.Write, slot.ShowId)));
                }
            }

            return listed;
        });

        rundowns.MapGet("/{date}/{blockKey:guid}", async (
            DateOnly date, Guid blockKey, HttpContext context, RundownService service, PortalDbContext db,
            PlanningService planning, CancellationToken cancellationToken) =>
        {
            var sheet = await service.SheetAsync(date, blockKey, cancellationToken);
            var replaces = sheet is not null
                && await ReplacesAsync(planning, service, context, sheet.Slot, cancellationToken);
            if (sheet is null || (!replaces && !Can(context, AccessLevel.Read, sheet.Slot.ShowId)))
            {
                return NotFound();
            }

            var canWrite = replaces || Can(context, AccessLevel.Write, sheet.Slot.ShowId);
            var name = await db.Shows.IgnoreQueryFilters().Where(s => s.Id == sheet.Slot.ShowId)
                .Select(s => s.Name).SingleAsync(cancellationToken);
            return Results.Ok(new SheetView(
                sheet, name, canWrite, canWrite ? await service.SoundsAsync(sheet.Slot, cancellationToken) : []));
        });

        rundowns.MapPost("/{date}/{blockKey:guid}", async (
            DateOnly date, Guid blockKey, HttpContext context, RundownService service, PlanningService planning,
            CancellationToken cancellationToken) =>
            await RefuseSlotAsync(planning, service, context, date, blockKey, cancellationToken)
                ?? Answer(await service.OpenAsync(date, blockKey, cancellationToken)));

        rundowns.MapPost("/{date}/{blockKey:guid}/lines", async (
            DateOnly date, Guid blockKey, AddRequest request, HttpContext context, RundownService service,
            PlanningService planning, CancellationToken cancellationToken) =>
        {
            if (await RefuseSlotAsync(planning, service, context, date, blockKey, cancellationToken) is { } refusal)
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
            PlanningService planning, CancellationToken cancellationToken) =>
            await RefuseLineAsync(planning, service, context, id, cancellationToken)
                ?? Answer(await service.UpdateAsync(
                    User(context).UserId, id, request.Version, request.Line, cancellationToken)));

        lines.MapDelete("/", async (
            Guid id, HttpContext context, RundownService service, PlanningService planning,
            CancellationToken cancellationToken) =>
            await RefuseLineAsync(planning, service, context, id, cancellationToken)
                ?? Answer(await service.RemoveAsync(User(context).UserId, id, cancellationToken)));

        lines.MapPost("/restore", async (
            Guid id, HttpContext context, RundownService service, PlanningService planning,
            CancellationToken cancellationToken) =>
            await RefuseLineAsync(planning, service, context, id, cancellationToken)
                ?? Answer(await service.RestoreAsync(id, cancellationToken)));

        lines.MapPost("/move", async (
            Guid id, MoveRequest request, HttpContext context, RundownService service,
            PlanningService planning, CancellationToken cancellationToken) =>
            await RefuseLineAsync(planning, service, context, id, cancellationToken)
                ?? Answer(await service.MoveAsync(User(context).UserId, id, request.AfterId, cancellationToken)));

        lines.MapPost("/lock", async (
            Guid id, HttpContext context, RundownService service, PlanningService planning,
            CancellationToken cancellationToken) =>
            await RefuseLineAsync(planning, service, context, id, cancellationToken)
                ?? Answer(await service.AcquireAsync(User(context).UserId, id, cancellationToken)));

        lines.MapDelete("/lock", async (
            Guid id, HttpContext context, RundownService service, PlanningService planning,
            CancellationToken cancellationToken) =>
        {
            if (await RefuseLineAsync(planning, service, context, id, cancellationToken) is { } refusal)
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
        PlanningService planning, RundownService service, HttpContext context, DateOnly date, Guid blockKey,
        CancellationToken cancellationToken)
    {
        var slot = await service.FindSlotAsync(date, blockKey, cancellationToken);
        return slot is not null && await ReplacesAsync(planning, service, context, slot, cancellationToken)
            ? null
            : Refusal(context, slot?.ShowId);
    }

    private static async Task<IResult?> RefuseLineAsync(
        PlanningService planning, RundownService service, HttpContext context, Guid id,
        CancellationToken cancellationToken)
    {
        if (await service.SlotOfLineAsync(id, cancellationToken) is { Orphan: false } slot
            && await ReplacesAsync(planning, service, context, slot, cancellationToken))
        {
            return null;
        }

        return Refusal(context, await service.ShowOfLineAsync(id, cancellationToken));
    }

    /// <summary>Un remplacement approuvé ouvre ce conducteur, et lui seul.</summary>
    private static async Task<bool> ReplacesAsync(
        PlanningService planning, RundownService service, HttpContext context, RundownSlot slot,
        CancellationToken cancellationToken)
    {
        var covered = await planning.SubstitutionsAsync(User(context).UserId, cancellationToken);
        return !slot.Orphan && covered.Count > 0
            && covered.Contains(await RefAsync(service, slot, cancellationToken));
    }

    private static async Task<ShiftRef> RefAsync(
        RundownService service, RundownSlot slot, CancellationToken cancellationToken) =>
        new(slot.ShowId, slot.Date, await service.SlotKeyAsync(slot.Date, slot.BlockKey, cancellationToken));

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
