using System.Globalization;
using AzuraPortail.Api.Accounts;
using AzuraPortail.Core;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audit;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Ads;
using AzuraPortail.Infrastructure.Archive;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Api;

/// <summary>Justificatif d'une campagne et extraits des passages prouvés (PUB-09).</summary>
public static partial class AdEndpoints
{
    private static void MapReport(RouteGroupBuilder report)
    {
        report.MapGet("", async (
            Guid id, PortalDbContext db, AdReportReader reader, TimeProvider time,
            CancellationToken cancellationToken) =>
        {
            var clock = await SegmentEndpoints.ClockAsync(db, time, cancellationToken);
            return await reader.ReadAsync(id, clock, cancellationToken) is { } found ? Results.Ok(found) : NotFound();
        }).RequireAccess(PortalAction.Campaigns, AccessLevel.Read);

        foreach (var format in new[] { "pdf", "csv" })
        {
            report.MapGet($"/{format}", async (
                Guid id,
                HttpContext context,
                PortalDbContext db,
                AdReportReader reader,
                AuditLog audit,
                TimeProvider time,
                CancellationToken cancellationToken) =>
            {
                var clock = await SegmentEndpoints.ClockAsync(db, time, cancellationToken);
                if (await reader.ReadAsync(id, clock, cancellationToken) is not { } found)
                {
                    return NotFound();
                }

                var station = await db.Stations.AsNoTracking().OrderBy(s => s.CreatedAt).FirstAsync(cancellationToken);
                byte[] file;
                if (format == "csv")
                {
                    file = AdReportReader.ToCsv(found);
                }
                else
                {
                    var logo = await db.StationAssets.AsNoTracking()
                        .Where(a => a.Kind == AssetKind.LogoLight).Select(a => a.Data)
                        .FirstOrDefaultAsync(cancellationToken);
                    file = AdReportPdf.Render(found, station, logo, clock.ToLocal(clock.UtcNow));
                }

                var name = $"justificatif-{clock.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.{format}";
                audit.Add(station.Id, AuditActions.CampaignReportExported, "campaign", found.CampaignId, found.Campaign,
                    after: new { Format = format, found.Aired });
                await db.SaveChangesAsync(cancellationToken);
                Private(context);
                return Results.File(file, format == "csv" ? "text/csv; charset=utf-8" : "application/pdf", name);
            }).RequireAccess(PortalAction.Campaigns, AccessLevel.Read);
        }

        // Seul un passage prouvé de cette campagne s'écoute : le commercial n'a pas l'archive libre.
        report.MapGet("/passages/{placementId:guid}/audio", async (
            Guid id,
            Guid placementId,
            bool? download,
            HttpContext context,
            PortalDbContext db,
            AdReportReader reader,
            ArchiveReader archive,
            AuditLog audit,
            TimeProvider time,
            CancellationToken cancellationToken) =>
        {
            var user = context.Features.GetRequiredFeature<SignedInUser>();
            if (!user.Rights.Allows(
                    PortalAction.ListenArchive, AccessLevel.Read, verified: AccessCondition.CampaignExtract))
            {
                return ApiErrors.Problem(StatusCodes.Status403Forbidden, ApiErrors.Forbidden);
            }

            var clock = await SegmentEndpoints.ClockAsync(db, time, cancellationToken);
            var found = await reader.ReadAsync(id, clock, cancellationToken);
            if (found?.Lines.SingleOrDefault(l => l.PlacementId == placementId) is not { } line)
            {
                return NotFound();
            }

            var span = AdReportReader.ExtractSpan(line.Start, line.End);
            if (!line.HasExtract || await archive.OpenAsync(span, cancellationToken) is not { } sound)
            {
                return ApiErrors.Problem(StatusCodes.Status409Conflict, ApiErrors.ArchiveGap);
            }

            string? name = null;
            if (download == true)
            {
                name = "passage-" + line.Start.ToString("yyyy-MM-dd'_'HH'h'mm'm'ss", CultureInfo.InvariantCulture)
                    + ".mp3";
                audit.Add(
                    await db.Stations.Select(s => s.Id).FirstAsync(cancellationToken),
                    AuditActions.ArchiveExtracted, "campaign", found.CampaignId, name,
                    after: new { From = clock.ToLocal(span.Start), To = clock.ToLocal(span.End) });
                await db.SaveChangesAsync(cancellationToken);
            }

            Private(context);
            return Results.Stream(sound, "audio/mpeg", name, enableRangeProcessing: true);
        }).RequireAccess(PortalAction.Campaigns, AccessLevel.Read);
    }

    private static void Private(HttpContext context)
    {
        context.Response.Headers.CacheControl = "private, no-store";
        context.Response.Headers.XContentTypeOptions = "nosniff";
    }
}
