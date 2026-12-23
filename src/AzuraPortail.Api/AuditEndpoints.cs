using System.Globalization;
using System.Text;
using System.Text.Json;
using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Texts;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Api;

/// <summary>Lecture seule : aucune route ne modifie ni n'efface le journal.</summary>
public static class AuditEndpoints
{
    public const int PageSize = 50;

    /// <summary>Jours en heure de la station, bornes comprises.</summary>
    public sealed record AuditFilter(DateOnly? From, DateOnly? To, Guid? ActorId, string? Action);

    public sealed record ActionView(string Code, string Label);

    public sealed record EntryView(
        Guid Id,
        DateTimeOffset At,
        Guid? ActorId,
        string Actor,
        string Action,
        string ActionLabel,
        string ObjectType,
        Guid? ObjectId,
        string Object,
        JsonElement? Before,
        JsonElement? After);

    /// <summary><see cref="Next"/> : à repasser dans « cursor » pour la page suivante.</summary>
    public sealed record PageView(IReadOnlyList<EntryView> Entries, Guid? Next);

    public static void MapAudit(this IEndpointRouteBuilder routes)
    {
        var audit = routes.MapGroup("/api/audit").RequireAccess(PortalAction.ManageSettings, AccessLevel.Read);

        audit.MapGet("/actions", () => AuditActions.All.Select(code => new ActionView(code, Label(code))));

        audit.MapGet("", async (
            [AsParameters] AuditFilter filter,
            Guid? cursor,
            PortalDbContext db,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var clock = await ClockAsync(db, timeProvider, cancellationToken);
            var query = Filtered(db, filter, clock);
            if (cursor is not null)
            {
                var last = await db.AuditEntries.Where(e => e.Id == cursor)
                    .Select(e => new { e.At, e.Id })
                    .SingleOrDefaultAsync(cancellationToken);
                if (last is null)
                {
                    return ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest);
                }

                query = query.Where(e => e.At < last.At || (e.At == last.At && e.Id.CompareTo(last.Id) < 0));
            }

            var entries = await Ordered(query).Take(PageSize + 1).ToListAsync(cancellationToken);
            var page = entries.Take(PageSize).Select(e => ToView(e, clock)).ToList();
            return Results.Ok(new PageView(page, entries.Count > PageSize ? page[^1].Id : null));
        });

        audit.MapGet("/export", async (
            [AsParameters] AuditFilter filter,
            PortalDbContext db,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var clock = await ClockAsync(db, timeProvider, cancellationToken);
            var entries = Ordered(Filtered(db, filter, clock)).AsAsyncEnumerable();
            return Results.Stream(
                stream => WriteCsvAsync(stream, entries, clock, cancellationToken),
                "text/csv; charset=utf-8",
                $"journal-{clock.Today:yyyy-MM-dd}.csv");
        });
    }

    private static async Task<StationClock> ClockAsync(
        PortalDbContext db,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var timeZone = await db.Stations.Select(s => s.TimeZone).SingleAsync(cancellationToken);
        return StationClock.TryCreate(timeZone, timeProvider)
            ?? throw new InvalidOperationException("Fuseau de la station inconnu.");
    }

    private static IQueryable<AuditEntry> Filtered(PortalDbContext db, AuditFilter filter, StationClock clock)
    {
        var query = db.AuditEntries.AsNoTracking();
        if (filter.From is { } from)
        {
            var start = clock.DayOf(from).StartUtc;
            query = query.Where(e => e.At >= start);
        }

        if (filter.To is { } to)
        {
            var end = clock.DayOf(to).EndUtc;
            query = query.Where(e => e.At < end);
        }

        if (filter.ActorId is { } actorId)
        {
            query = query.Where(e => e.ActorId == actorId);
        }

        if (!string.IsNullOrEmpty(filter.Action))
        {
            query = query.Where(e => e.Action == filter.Action);
        }

        return query;
    }

    private static IOrderedQueryable<AuditEntry> Ordered(IQueryable<AuditEntry> query) =>
        query.OrderByDescending(e => e.At).ThenByDescending(e => e.Id);

    private static EntryView ToView(AuditEntry entry, StationClock clock) => new(
        entry.Id,
        clock.ToLocal(entry.At),
        entry.ActorId,
        entry.ActorName ?? ServerTexts.Get("audit.actor.server"),
        entry.Action,
        Label(entry.Action),
        entry.ObjectType,
        entry.ObjectId,
        entry.ObjectLabel,
        Parse(entry.Before),
        Parse(entry.After));

    private static string Label(string action) => ServerTexts.Get("audit.action." + action);

    private static JsonElement? Parse(string? json) =>
        json is null ? null : JsonSerializer.Deserialize<JsonElement>(json);

    // Point-virgule et BOM : ouverture directe dans un tableur réglé en français.
    private static async Task WriteCsvAsync(
        Stream stream,
        IAsyncEnumerable<AuditEntry> entries,
        StationClock clock,
        CancellationToken cancellationToken)
    {
        await using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        await writer.WriteAsync(Line(
            [.. new[] { "date", "actor", "action", "object", "before", "after" }
                .Select(column => ServerTexts.Get("audit.csv." + column))]));
        await foreach (var entry in entries.WithCancellation(cancellationToken))
        {
            await writer.WriteAsync(Line(
                clock.ToLocal(entry.At).ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
                entry.ActorName ?? ServerTexts.Get("audit.actor.server"),
                Label(entry.Action),
                entry.ObjectLabel,
                entry.Before,
                entry.After));
        }
    }

    private static string Line(params string?[] cells) => string.Join(';', cells.Select(Cell)) + "\r\n";

    private static string Cell(string? value)
    {
        value ??= string.Empty;

        // Un tableur exécute une cellule qui commence ainsi : l'apostrophe l'en empêche.
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r' or '\n')
        {
            value = "'" + value;
        }

        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }
}
