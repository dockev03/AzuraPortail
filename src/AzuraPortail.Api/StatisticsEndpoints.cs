using System.Globalization;
using System.Text;
using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Documents;
using AzuraPortail.Core.Statistics;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Statistics;
using AzuraPortail.Infrastructure.Texts;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Api;

/// <summary>Statistiques d'audience (PIL-01) et relevé des titres diffusés (PIL-03).</summary>
public static class StatisticsEndpoints
{
    private const string InvalidPeriod = "statistics_period_invalid";
    private const string InvalidFormat = "airlog_format_invalid";
    private const string FormatTaken = "airlog_format_name_taken";

    private const int PreviewLines = 200;
    private const int MaxIncomplete = 100;

    public sealed record AudienceData(
        DateOnly From, DateOnly To, string View, int Weeks, bool CanSeeHours, IReadOnlyList<AudienceRow> Rows);

    public sealed record FormatView(Guid? Id, string Name, AirLogLayout Layout);

    public sealed record FormatRequest(string Name, AirLogLayout Layout);

    /// <param name="Fields">Champs absents.</param>
    public sealed record IncompleteTrack(
        Guid? TrackId, string Title, string Artist, int Plays, IReadOnlyList<string> Fields);

    /// <param name="Lines">Les premières seulement : le fichier les contient toutes.</param>
    public sealed record AirLogView(
        DateOnly From,
        DateOnly To,
        int Total,
        IReadOnlyList<AirLogLine> Lines,
        IReadOnlyList<AirLogGap> Gaps,
        IReadOnlyList<IncompleteTrack> Incomplete,
        int IncompleteTotal,
        IReadOnlyList<FormatView> Formats);

    private sealed record Station(Guid Id, StationClock Clock);

    public static void MapStatistics(this IEndpointRouteBuilder routes)
    {
        var statistics = routes.MapGroup("/api/statistics");

        statistics.MapGet("/audience", async (
            HttpContext context,
            PortalDbContext db,
            AudienceReport report,
            TimeProvider timeProvider,
            CancellationToken cancellationToken,
            string view = AudienceView.Show,
            DateOnly? from = null,
            DateOnly? to = null,
            int weeks = AudienceRules.DefaultWeeks) =>
        {
            var (data, refusal) = await AudienceAsync(
                context, db, report, timeProvider, view, from, to, weeks, cancellationToken);
            return refusal ?? Results.Ok(data);
        }).RequireReadSomewhere(PortalAction.Statistics);

        statistics.MapGet("/audience/csv", async (
            HttpContext context,
            PortalDbContext db,
            AudienceReport report,
            TimeProvider timeProvider,
            CancellationToken cancellationToken,
            string view = AudienceView.Show,
            DateOnly? from = null,
            DateOnly? to = null,
            int weeks = AudienceRules.DefaultWeeks) =>
        {
            var (data, refusal) = await AudienceAsync(
                context, db, report, timeProvider, view, from, to, weeks, cancellationToken);
            return refusal ?? File(
                AudienceCsv(data!), $"audience-{Day(data!.From)}-{Day(data.To)}.csv");
        }).RequireReadSomewhere(PortalAction.Statistics);

        var log = routes.MapGroup("/api/airlog");

        log.MapGet("", async (
            PortalDbContext db,
            AirLogReport report,
            TimeProvider timeProvider,
            CancellationToken cancellationToken,
            DateOnly? from = null,
            DateOnly? to = null,
            bool dressing = false) =>
        {
            if (await StationAsync(db, timeProvider, cancellationToken) is not { } station)
            {
                return ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound);
            }

            var last = to ?? station.Clock.Today;
            var first = from ?? last.AddDays(-6);
            if (!IsPeriod(first, last, AirLogReport.MaxDays))
            {
                return ApiErrors.Problem(StatusCodes.Status400BadRequest, InvalidPeriod);
            }

            var data = await report.BuildAsync(
                station.Id, station.Clock, first, last, dressing, cancellationToken);
            var incomplete = Incomplete(data.Lines);
            return Results.Ok(new AirLogView(
                first,
                last,
                data.Lines.Count,
                [.. data.Lines.Take(PreviewLines)],
                data.Gaps,
                [.. incomplete.Take(MaxIncomplete)],
                incomplete.Count,
                await FormatsAsync(db, cancellationToken)));
        }).RequireAccess(PortalAction.AirLog, AccessLevel.Write);

        log.MapGet("/csv", async (
            PortalDbContext db,
            AirLogReport report,
            TimeProvider timeProvider,
            CancellationToken cancellationToken,
            DateOnly from,
            DateOnly to,
            Guid? format = null,
            bool dressing = false) =>
        {
            if (await StationAsync(db, timeProvider, cancellationToken) is not { } station)
            {
                return ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound);
            }

            if (!IsPeriod(from, to, AirLogReport.MaxDays))
            {
                return ApiErrors.Problem(StatusCodes.Status400BadRequest, InvalidPeriod);
            }

            var layout = format is { } id
                ? (await db.AirLogFormats.AsNoTracking().SingleOrDefaultAsync(f => f.Id == id, cancellationToken))
                    ?.Layout
                : CompleteFormat().Layout;
            if (layout is null)
            {
                return ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound);
            }

            var data = await report.BuildAsync(station.Id, station.Clock, from, to, dressing, cancellationToken);
            return File(AirLogCsv(layout, data.Lines), $"releve-titres-{Day(from)}-{Day(to)}.csv");
        }).RequireAccess(PortalAction.AirLog, AccessLevel.Write);

        log.MapPost("/formats", async (
            FormatRequest request, PortalDbContext db, AuditLog audit, CancellationToken cancellationToken) =>
        {
            if (await db.FirstStationIdAsync(cancellationToken) is not { } stationId
                || Name(request) is not { } name
                || await db.AirLogFormats.CountAsync(cancellationToken) >= AirLogFormat.MaxFormats)
            {
                return ApiErrors.Problem(StatusCodes.Status400BadRequest, InvalidFormat);
            }

            if (await db.AirLogFormats.AnyAsync(f => f.Name == name, cancellationToken))
            {
                return ApiErrors.Problem(StatusCodes.Status409Conflict, FormatTaken);
            }

            var format = new AirLogFormat { StationId = stationId, Name = name, Layout = request.Layout };
            db.AirLogFormats.Add(format);
            audit.Add(stationId, "airlog_format.created", "airlog_format", format.Id, name, after: Values(format));
            await db.SaveChangesAsync(cancellationToken);
            return Results.Ok(new { format.Id });
        }).RequireAccess(PortalAction.AirLog, AccessLevel.Write);

        log.MapPut("/formats/{id:guid}", async (
            Guid id,
            FormatRequest request,
            PortalDbContext db,
            AuditLog audit,
            CancellationToken cancellationToken) =>
        {
            if (Name(request) is not { } name)
            {
                return ApiErrors.Problem(StatusCodes.Status400BadRequest, InvalidFormat);
            }

            if (await db.AirLogFormats.SingleOrDefaultAsync(f => f.Id == id, cancellationToken) is not { } format)
            {
                return ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound);
            }

            if (await db.AirLogFormats.AnyAsync(f => f.Name == name && f.Id != id, cancellationToken))
            {
                return ApiErrors.Problem(StatusCodes.Status409Conflict, FormatTaken);
            }

            var before = Values(format);
            (format.Name, format.Layout) = (name, request.Layout);
            audit.Add(format.StationId, "airlog_format.updated", "airlog_format", id, name, before, Values(format));
            await db.SaveChangesAsync(cancellationToken);
            return Results.NoContent();
        }).RequireAccess(PortalAction.AirLog, AccessLevel.Write);

        log.MapDelete("/formats/{id:guid}", async (
            Guid id,
            PortalDbContext db,
            AuditLog audit,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            if (await db.AirLogFormats.SingleOrDefaultAsync(f => f.Id == id, cancellationToken) is not { } format)
            {
                return ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound);
            }

            format.DeletedAt = timeProvider.GetUtcNow();
            audit.Add(
                format.StationId, "airlog_format.deleted", "airlog_format", id, format.Name, Values(format));
            await db.SaveChangesAsync(cancellationToken);
            return Results.NoContent();
        }).RequireAccess(PortalAction.AirLog, AccessLevel.Write);
    }

    private static async Task<(AudienceData? Data, IResult? Refusal)> AudienceAsync(
        HttpContext context,
        PortalDbContext db,
        AudienceReport report,
        TimeProvider timeProvider,
        string view,
        DateOnly? from,
        DateOnly? to,
        int weeks,
        CancellationToken cancellationToken)
    {
        if (await StationAsync(db, timeProvider, cancellationToken) is not { } station)
        {
            return (null, ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound));
        }

        var last = to ?? station.Clock.Today;
        var first = from ?? last.AddDays(-6);
        if (!AudienceView.IsKnown(view) || weeks is < 1 or > AudienceRules.MaxWeeks
            || !IsPeriod(first, last, AudienceReport.MaxDays))
        {
            return (null, ApiErrors.Problem(StatusCodes.Status400BadRequest, InvalidPeriod));
        }

        var rights = context.Features.GetRequiredFeature<SignedInUser>().Rights;
        var canSeeHours = rights.Allows(PortalAction.Statistics, AccessLevel.Read);
        if (view == AudienceView.Hour && !canSeeHours)
        {
            return (null, ApiErrors.Problem(StatusCodes.Status403Forbidden, ApiErrors.Forbidden));
        }

        var rows = await report.BuildAsync(station.Clock, rights, view, first, last, weeks, cancellationToken);
        return (new(first, last, view, weeks, canSeeHours, rows), null);
    }

    private static async Task<Station?> StationAsync(
        PortalDbContext db, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var station = await db.Stations.OrderBy(s => s.CreatedAt).Select(s => new { s.Id, s.TimeZone })
            .FirstOrDefaultAsync(cancellationToken);
        return station is not null && StationClock.TryCreate(station.TimeZone, timeProvider) is { } clock
            ? new(station.Id, clock)
            : null;
    }

    private static bool IsPeriod(DateOnly first, DateOnly last, int maxDays) =>
        first <= last && last.DayNumber - first.DayNumber < maxDays && first.Year >= 2000 && last.Year <= 2100;

    private static string? Name(FormatRequest request) =>
        request.Name?.Trim() is { Length: > 0 and <= AirLogFormat.MaxNameLength } name
            && !name.Any(char.IsControl)
            && request.Layout is not null
            && request.Layout.IsValid()
                ? name
                : null;

    private static object Values(AirLogFormat format) => new { format.Name, format.Layout };

    /// <summary>Le format intégré : tous les champs d'une diffusion.</summary>
    private static FormatView CompleteFormat() => new(
        null,
        ServerTexts.Get("airlog.complete"),
        new(
            [.. AirLogField.All
                .Where(f => f != AirLogField.Text && AirLogField.Fits(f, AirLogGrouping.Play))
                .Select(f => new AirLogColumn(f, FieldName(f)))],
            AirLogGrouping.Play,
            AirLogSeparator.Semicolon,
            AirLogDateFormat.French,
            AirLogDurationFormat.Clock,
            true));

    private static async Task<List<FormatView>> FormatsAsync(
        PortalDbContext db, CancellationToken cancellationToken) =>
    [
        CompleteFormat(),
        .. (await db.AirLogFormats.AsNoTracking().OrderBy(f => f.Name).ToListAsync(cancellationToken))
            .Select(f => new FormatView(f.Id, f.Name, f.Layout)),
    ];

    private static string FieldName(string field) => ServerTexts.Get("airlog.field." + field);

    private static List<IncompleteTrack> Incomplete(IReadOnlyList<AirLogLine> lines) =>
    [
        .. AirLogRules.ByTitle(lines)
            .Select(line => new IncompleteTrack(
                line.TrackId, line.Title, line.Artist, line.Count, [.. AirLogRules.Missing(line)]))
            .Where(track => track.Fields.Count > 0)
            .OrderByDescending(track => track.Plays),
    ];

    private static string AirLogCsv(AirLogLayout layout, IReadOnlyList<AirLogLine> lines)
    {
        var words = new AirLogWords(
            ServerTexts.Get("airlog.mode.live"),
            ServerTexts.Get("airlog.mode.h24"),
            ServerTexts.Get("airlog.yes"),
            ServerTexts.Get("airlog.no"),
            ServerTexts.Get("airlog.kind.music"),
            ServerTexts.Get("airlog.kind.dressing"),
            FieldName);
        var separator = AirLogSeparator.Of(layout.Separator) ?? ';';
        var rows = layout.Grouping == AirLogGrouping.Title ? AirLogRules.ByTitle(lines) : lines;
        var text = new StringBuilder();
        if (layout.HasHeader)
        {
            text.Append(Csv.Line(separator, layout.Columns.Select(c => c.Header)));
        }

        foreach (var row in rows)
        {
            text.Append(Csv.Line(separator, layout.Columns.Select(c => AirLogRules.Cell(c, row, layout, words))));
        }

        return text.ToString();
    }

    private static string AudienceCsv(AudienceData data)
    {
        var text = new StringBuilder(Csv.Line(
        [
            .. new[]
            {
                "date", "start", "end", "utc_offset", "label", "average", "maximum", "samples", "incomplete",
                "reference", "weeks", "delta",
            }.Select(column => ServerTexts.Get("audience.csv." + column)),
        ]));
        foreach (var row in data.Rows)
        {
            text.Append(Csv.Line(
                row.Start.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                row.Start.ToString("HH:mm", CultureInfo.InvariantCulture),
                row.End.ToString("HH:mm", CultureInfo.InvariantCulture),
                row.Start.ToString("'UTC'zzz", CultureInfo.InvariantCulture),
                row.Label,
                Number(row.Average),
                row.Maximum?.ToString(CultureInfo.InvariantCulture),
                $"{row.Taken}/{row.Expected}",
                ServerTexts.Get(row.Incomplete ? "airlog.yes" : "airlog.no"),
                Number(row.Reference),
                row.ReferenceWeeks.ToString(CultureInfo.InvariantCulture),
                Number(row.Delta)));
        }

        return text.ToString();
    }

    /// <summary>Virgule décimale, pour un tableur réglé en français.</summary>
    private static string? Number(double? value) =>
        value?.ToString("0.#", CultureInfo.InvariantCulture).Replace('.', ',');

    private static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    // BOM : un tableur réglé en français lit les accents.
    private static IResult File(string content, string name) => Results.File(
        [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(content)], "text/csv", name);
}
