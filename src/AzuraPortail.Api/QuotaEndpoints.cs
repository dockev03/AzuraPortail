using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Music;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Music;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Api;

/// <summary>Part francophone (MUS-05).</summary>
public static class QuotaEndpoints
{
    private const string InvalidPeriod = "quota_period_invalid";
    private const string InvalidSlot = "quota_slot_invalid";

    public sealed record ReportView(DateOnly From, DateOnly To, DateOnly Today, QuotaData Data, bool CanEditSlots);

    public sealed record SlotRequest(string Name, int Days, TimeOnly Start, TimeOnly End, int Threshold);

    public static void MapQuota(this IEndpointRouteBuilder routes)
    {
        var quota = routes.MapGroup("/api/music/quota");

        quota.MapGet("", async (
            HttpContext context,
            PortalDbContext db,
            QuotaReport report,
            TimeProvider timeProvider,
            CancellationToken cancellationToken,
            DateOnly? from = null,
            DateOnly? to = null) =>
        {
            var station = await db.Stations.OrderBy(s => s.CreatedAt).Select(s => new { s.Id, s.TimeZone })
                .FirstOrDefaultAsync(cancellationToken);
            if (station is null
                || StationClock.TryCreate(station.TimeZone, timeProvider) is not { } clock)
            {
                return ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound);
            }

            var first = from ?? clock.Today;
            var last = to ?? first;
            if (last < first || last.DayNumber - first.DayNumber >= QuotaReport.MaxDays
                || first.Year < 2000 || last.Year > 2100)
            {
                return ApiErrors.Problem(StatusCodes.Status400BadRequest, InvalidPeriod);
            }

            var canEdit = context.Features.GetRequiredFeature<SignedInUser>().Rights
                .Allows(PortalAction.QuotaRules, AccessLevel.Write);
            return Results.Ok(new ReportView(
                first,
                last,
                clock.Today,
                await report.BuildAsync(station.Id, first, last, cancellationToken),
                canEdit));
        }).RequireReadSomewhere(PortalAction.MusicLibrary);

        quota.MapPost("/slots", async (
            SlotRequest request, PortalDbContext db, AuditLog audit, CancellationToken cancellationToken) =>
        {
            if (await db.FirstStationIdAsync(cancellationToken) is not { } stationId
                || Name(request) is not { } name
                || await db.QuotaSlots.CountAsync(cancellationToken) >= QuotaSlot.MaxSlots)
            {
                return ApiErrors.Problem(StatusCodes.Status400BadRequest, InvalidSlot);
            }

            var slot = new QuotaSlot
            {
                StationId = stationId,
                Name = name,
                Days = request.Days,
                Start = request.Start,
                End = request.End,
                Threshold = request.Threshold,
            };
            db.QuotaSlots.Add(slot);
            audit.Add(stationId, AuditActions.QuotaSlotCreated, "quota_slot", slot.Id, name, after: Values(slot));
            await db.SaveChangesAsync(cancellationToken);
            return Results.Ok(new { slot.Id });
        }).RequireAccess(PortalAction.QuotaRules, AccessLevel.Write);

        quota.MapPut("/slots/{id:guid}", async (
            Guid id,
            SlotRequest request,
            PortalDbContext db,
            AuditLog audit,
            CancellationToken cancellationToken) =>
        {
            if (Name(request) is not { } name)
            {
                return ApiErrors.Problem(StatusCodes.Status400BadRequest, InvalidSlot);
            }

            if (await db.QuotaSlots.SingleOrDefaultAsync(s => s.Id == id, cancellationToken) is not { } slot)
            {
                return ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound);
            }

            var before = Values(slot);
            (slot.Name, slot.Days, slot.Start, slot.End, slot.Threshold) =
                (name, request.Days, request.Start, request.End, request.Threshold);
            audit.Add(slot.StationId, AuditActions.QuotaSlotUpdated, "quota_slot", id, name, before, Values(slot));
            await db.SaveChangesAsync(cancellationToken);
            return Results.NoContent();
        }).RequireAccess(PortalAction.QuotaRules, AccessLevel.Write);

        quota.MapDelete("/slots/{id:guid}", async (
            Guid id,
            PortalDbContext db,
            AuditLog audit,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            if (await db.QuotaSlots.SingleOrDefaultAsync(s => s.Id == id, cancellationToken) is not { } slot)
            {
                return ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound);
            }

            slot.DeletedAt = timeProvider.GetUtcNow();
            audit.Add(slot.StationId, AuditActions.QuotaSlotDeleted, "quota_slot", id, slot.Name, Values(slot));
            await db.SaveChangesAsync(cancellationToken);
            return Results.NoContent();
        }).RequireAccess(PortalAction.QuotaRules, AccessLevel.Write);
    }

    /// <returns>Le nom nettoyé, nul si la tranche est refusée.</returns>
    private static string? Name(SlotRequest request) =>
        request.Name?.Trim() is { Length: > 0 and <= QuotaSlot.MaxNameLength } name
            && !name.Any(char.IsControl)
            && request.Days is > 0 and <= QuotaSlot.AllDays
            && request.Threshold is >= 1 and <= 100
                ? name
                : null;

    private static object Values(QuotaSlot slot) =>
        new { slot.Name, slot.Days, slot.Start, slot.End, slot.Threshold };
}
