using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Reports;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Api;

/// <summary>Rapports d'émission (PIL-05) : mêmes droits que les statistiques, émission par émission.</summary>
public static class ShowReportEndpoints
{
    private const int MaxDays = 31;
    private const string InvalidPeriod = "report_period_invalid";

    /// <param name="SentAt">Nul : pas encore envoyé, ou créneau antérieur à l'envoi automatique.</param>
    public sealed record ReportItem(
        DateOnly Date,
        Guid Key,
        string Show,
        DateTimeOffset Start,
        DateTimeOffset End,
        DateTimeOffset? SentAt,
        int? Recipients,
        bool? Complete);

    public sealed record ReportList(DateOnly From, DateOnly To, IReadOnlyList<ReportItem> Items);

    public static void MapShowReports(this IEndpointRouteBuilder routes)
    {
        var reports = routes.MapGroup("/api/reports");

        reports.MapGet("", async (
            HttpContext context,
            PortalDbContext db,
            ShowReports service,
            TimeProvider timeProvider,
            CancellationToken cancellationToken,
            DateOnly? from = null,
            DateOnly? to = null) =>
        {
            if (await ClockAsync(db, timeProvider, cancellationToken) is not { } clock)
            {
                return ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound);
            }

            var last = to ?? clock.Today;
            var first = from ?? last.AddDays(-6);
            if (first > last || last.DayNumber - first.DayNumber >= MaxDays || first.Year < 2000 || last.Year > 2100)
            {
                return ApiErrors.Problem(StatusCodes.Status400BadRequest, InvalidPeriod);
            }

            var rights = context.Features.GetRequiredFeature<SignedInUser>().Rights;
            var now = timeProvider.GetUtcNow();
            var blocks = (await service.BlocksAsync(clock, first, last, cancellationToken))
                .Where(b => b.End <= now && rights.Allows(PortalAction.Statistics, AccessLevel.Read, b.ShowId))
                .OrderByDescending(b => b.Start)
                .ToList();
            var names = await db.Shows.AsNoTracking().IgnoreQueryFilters()
                .ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
            var sent = await db.ShowReports.AsNoTracking()
                .Where(r => r.Date >= first && r.Date <= last)
                .ToDictionaryAsync(r => (r.Date, r.BlockKey), cancellationToken);
            return Results.Ok(new ReportList(first, last,
            [
                .. blocks.Select(b =>
                {
                    var trace = sent.GetValueOrDefault((b.Date, b.Key));
                    return new ReportItem(
                        b.Date,
                        b.Key,
                        names.GetValueOrDefault(b.ShowId, string.Empty),
                        clock.ToLocal(b.Start),
                        clock.ToLocal(b.End),
                        trace is null ? null : clock.ToLocal(trace.CreatedAt),
                        trace?.Recipients,
                        trace?.IsComplete);
                }),
            ]));
        }).RequireReadSomewhere(PortalAction.Statistics);

        // Recalculé à chaque demande : il peut être plus complet que l'envoi.
        reports.MapGet("/{date}/{blockKey:guid}/pdf", async (
            DateOnly date,
            Guid blockKey,
            HttpContext context,
            PortalDbContext db,
            ShowReports service,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            if (date.Year is < 2000 or > 2100
                || await ClockAsync(db, timeProvider, cancellationToken) is not { } clock
                || (await service.BlocksAsync(clock, date, date, cancellationToken))
                    .FirstOrDefault(b => b.Key == blockKey && b.End <= timeProvider.GetUtcNow()) is not { } block)
            {
                return ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound);
            }

            var rights = context.Features.GetRequiredFeature<SignedInUser>().Rights;
            if (!rights.Allows(PortalAction.Statistics, AccessLevel.Read, block.ShowId))
            {
                return ApiErrors.Problem(StatusCodes.Status403Forbidden, ApiErrors.Forbidden);
            }

            var report = await service.BuildAsync(clock, block, cancellationToken);
            return Results.File(
                ShowReportDocument.ToPdf(report), "application/pdf", ShowReportDocument.FileName(report));
        }).RequireReadSomewhere(PortalAction.Statistics);
    }

    private static async Task<StationClock?> ClockAsync(
        PortalDbContext db, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var zone = await db.Stations.AsNoTracking().OrderBy(s => s.CreatedAt).Select(s => s.TimeZone)
            .FirstOrDefaultAsync(cancellationToken);
        return zone is not null && StationClock.TryCreate(zone, timeProvider) is { } clock ? clock : null;
    }
}
