using System.Security.Cryptography;
using System.Text.Json;
using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Music;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Planning;
using AzuraPortail.Infrastructure.Schedules;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace AzuraPortail.Api;

/// <summary>Grille semaine (GRI-01, GRI-02) et son export public.</summary>
public static class ScheduleEndpoints
{
    private const int MaxListed = 50;

    /// <summary>Jours détaillés dans l'export, exceptions appliquées.</summary>
    private const int ExportedDays = 14;

    /// <param name="PublishedAt">Heure de la station.</param>
    /// <param name="Shows">Nom des émissions citées, même inactives depuis.</param>
    public sealed record PublishedView(
        int? Number,
        DateTimeOffset? PublishedAt,
        IReadOnlyList<SlotContent> Slots,
        IReadOnlyList<ExceptionContent> Exceptions,
        IReadOnlyDictionary<Guid, string> Shows);

    /// <summary><paramref name="VersionId"/> et <paramref name="Revision"/> sont à renvoyer à chaque écriture.</summary>
    public sealed record DraftView(
        Guid? VersionId,
        int Revision,
        bool IsDraft,
        IReadOnlyList<SlotContent> Slots,
        IReadOnlyList<ExceptionContent> Exceptions,
        IReadOnlyList<ScheduleIssue> Issues,
        IReadOnlyDictionary<Guid, string> Shows);

    public sealed record DraftRequest(
        int Revision, SlotContent[] Slots, ExceptionContent[] Exceptions, Guid? VersionId = null);

    public sealed record TokenRequest(int Revision, Guid? VersionId = null);

    public sealed record PublishRequest(int Revision, Guid? VersionId = null, bool ConfirmGaps = false);

    public sealed record PreviewView(
        DraftView Draft,
        IReadOnlyList<Change<SlotContent>> Slots,
        IReadOnlyList<Change<ExceptionContent>> Exceptions,
        IReadOnlyList<ScheduleImpact> Impacts,
        IReadOnlyDictionary<Guid, string> Shows,
        IReadOnlyList<ReplacementView> Replacements,
        IReadOnlyList<BookingView> Bookings);

    public sealed record VersionView(Guid Id, int Number, DateTimeOffset PublishedAt, string Author, bool IsCurrent);

    public sealed record PublicSlot(DayOfWeek Day, TimeOnly Time, int DurationMinutes, string Kind, string? Show);

    /// <summary>Heures de la station, avec leur décalage.</summary>
    public sealed record PublicItem(DateTimeOffset Start, DateTimeOffset End, string Kind, string? Show);

    public sealed record PublicSchedule(
        string Station,
        string TimeZone,
        int Version,
        DateTimeOffset PublishedAt,
        IReadOnlyList<PublicSlot> Week,
        IReadOnlyList<PublicItem> Upcoming);

    public static void MapSchedule(this IEndpointRouteBuilder routes)
    {
        MapDraft(routes.MapGroup("/api/schedule"));

        routes.MapGet("/api/schedule", async (
            ScheduleService service, PortalDbContext db, TimeProvider time, CancellationToken cancellationToken) =>
        {
            var version = await service.PublishedAsync(cancellationToken);
            var clock = await SegmentEndpoints.ClockAsync(db, time, cancellationToken);
            var content = version?.ToContent() ?? ScheduleContent.Empty;
            return new PublishedView(
                version?.Number, version is null ? null : clock.ToLocal(version.PublishedAt!.Value), content.Slots,
                [.. content.Exceptions.Where(e => e.Date >= clock.Today)],
                await NamesAsync(db, cancellationToken, content));
        }).RequireActiveAccount();

        routes.MapGet("/api/public/schedule", ExportAsync).AllowAnonymous();
    }

    private static void MapDraft(RouteGroupBuilder schedule)
    {
        schedule.MapGet("/draft", async (
            ScheduleService service, PortalDbContext db, CancellationToken cancellationToken) =>
            await DraftAsync(service, db, cancellationToken))
            .RequireAccess(PortalAction.PublishSchedule, AccessLevel.Write);

        schedule.MapPut("/draft", async (
            DraftRequest request, HttpContext context, ScheduleService service, PortalDbContext db,
            CancellationToken cancellationToken) =>
            await service.SaveAsync(
                UserId(context), new(request.VersionId, request.Revision),
                new(request.Slots, request.Exceptions),
                cancellationToken) is { } error
                ? ToProblem(error)
                : Results.Ok(await DraftAsync(service, db, cancellationToken)))
            .RequireAccess(PortalAction.PublishSchedule, AccessLevel.Write);

        schedule.MapPost("/draft/discard", async (
            TokenRequest request, ScheduleService service, CancellationToken cancellationToken) =>
            Done(await service.DiscardAsync(new(request.VersionId, request.Revision), cancellationToken)))
            .RequireAccess(PortalAction.PublishSchedule, AccessLevel.Write);

        schedule.MapGet("/draft/preview", async (
            ScheduleService service, PlanningService planning, BookingService bookings, PortalDbContext db,
            CancellationToken cancellationToken) =>
        {
            var preview = await service.PreviewAsync(cancellationToken);
            var published = (await service.PublishedAsync(cancellationToken))?.ToContent() ?? ScheduleContent.Empty;
            return new PreviewView(
                await ToViewAsync(preview.State, db, cancellationToken),
                preview.Diff.Slots, preview.Diff.Exceptions, preview.Impacts,
                await NamesAsync(
                    db, cancellationToken, [published, preview.State.Content], preview.Impacts.Select(i => i.ShowId)),
                await planning.AffectedAsync(preview.State.Content, cancellationToken),
                await bookings.ConflictsAsync(preview.State.Content, cancellationToken));
        }).RequireAccess(PortalAction.PublishSchedule, AccessLevel.Write);

        schedule.MapPost("/draft/publish", async (
            PublishRequest request, HttpContext context, ScheduleService service, PlanningService planning,
            BookingService bookings, ClockPlanner clocks, PortalDbContext db, CancellationToken cancellationToken) =>
        {
            var error = await service.PublishAsync(
                UserId(context), new(request.VersionId, request.Revision), request.ConfirmGaps, cancellationToken);
            if (error is null)
            {
                // Sans attendre le travail périodique : les personnes touchées sont prévenues tout de suite.
                await planning.ReconcileAsync(cancellationToken);
                await bookings.WatchAsync(cancellationToken);
                if (await db.FirstStationIdAsync(cancellationToken) is { } stationId)
                {
                    await clocks.RequestAsync(stationId, cancellationToken);
                }
            }

            return Done(error);
        })
            .RequireAccess(PortalAction.PublishSchedule, AccessLevel.Write);

        schedule.MapGet("/versions", async (
            PortalDbContext db, TimeProvider time, CancellationToken cancellationToken) =>
        {
            var clock = await SegmentEndpoints.ClockAsync(db, time, cancellationToken);
            var versions = await db.ScheduleVersions.AsNoTracking()
                .Where(v => v.Status == ScheduleStatus.Published)
                .OrderByDescending(v => v.Number).Take(MaxListed)
                .Join(db.Users.IgnoreQueryFilters(), v => v.AuthorId, u => u.Id,
                    (v, u) => new { v.Id, v.Number, v.PublishedAt, u.Name })
                .OrderByDescending(v => v.Number)
                .ToListAsync(cancellationToken);
            return versions.Select((v, index) => new VersionView(
                v.Id, v.Number!.Value, clock.ToLocal(v.PublishedAt!.Value), v.Name, index == 0));
        }).RequireAccess(PortalAction.PublishSchedule, AccessLevel.Write);

        schedule.MapPost("/versions/{id:guid}/restore", async (
            Guid id, TokenRequest request, HttpContext context, ScheduleService service,
            CancellationToken cancellationToken) =>
            Done(await service.RestoreAsync(
                UserId(context), id, new(request.VersionId, request.Revision), cancellationToken)))
            .RequireAccess(PortalAction.PublishSchedule, AccessLevel.Write);
    }

    /// <summary>Ouvert à tous : la grille publiée seulement, sans nom de personne.</summary>
    private static async Task<IResult> ExportAsync(
        HttpContext context,
        ScheduleService service,
        PortalDbContext db,
        TimeProvider time,
        IOptions<JsonOptions> json,
        CancellationToken cancellationToken)
    {
        // Lisible depuis le site de la station : aucune session n'est utilisée ici.
        context.Response.Headers.AccessControlAllowOrigin = "*";
        if (await service.PublishedAsync(cancellationToken) is not { } version)
        {
            return ToProblem(ScheduleErrors.NotFound);
        }

        var station = await db.Stations.AsNoTracking().SingleAsync(cancellationToken);
        var clock = StationClock.TryCreate(station.TimeZone, time)!;
        var content = version.ToContent();
        var names = await NamesAsync(db, cancellationToken, content);
        var today = clock.Today;
        var body = JsonSerializer.SerializeToUtf8Bytes(
            new PublicSchedule(
                station.Name,
                station.TimeZone,
                version.Number!.Value,
                clock.ToLocal(version.PublishedAt!.Value),
                [.. content.Slots.Select(s => new PublicSlot(s.Day, s.Time, s.DurationMinutes, s.Kind, Name(s.ShowId)))],
                [.. ScheduleRules.Airings(content, clock, today, today.AddDays(ExportedDays - 1))
                    .Select(b => new PublicItem(
                        clock.ToLocal(b.StartUtc), clock.ToLocal(b.EndUtc), b.Planned.Kind, Name(b.Planned.ShowId)))]),
            json.Value.SerializerOptions);
        context.Response.Headers.CacheControl = "public, max-age=60";
        return Results.Bytes(
            body, "application/json; charset=utf-8",
            entityTag: new EntityTagHeaderValue($"\"{Convert.ToHexStringLower(SHA256.HashData(body))}\""));

        string? Name(Guid? id) => id is { } key ? names[key] : null;
    }

    private static async Task<DraftView> DraftAsync(
        ScheduleService service, PortalDbContext db, CancellationToken cancellationToken) =>
        await ToViewAsync(await service.StateAsync(cancellationToken), db, cancellationToken);

    private static async Task<DraftView> ToViewAsync(
        ScheduleState state, PortalDbContext db, CancellationToken cancellationToken) => new(
        state.Token.VersionId, state.Token.Revision, state.IsDraft, state.Content.Slots,
        state.Content.Exceptions, state.Issues, await NamesAsync(db, cancellationToken, state.Content));

    private static Task<Dictionary<Guid, string>> NamesAsync(
        PortalDbContext db, CancellationToken cancellationToken, ScheduleContent content) =>
        NamesAsync(db, cancellationToken, [content], []);

    private static Task<Dictionary<Guid, string>> NamesAsync(
        PortalDbContext db,
        CancellationToken cancellationToken,
        IReadOnlyList<ScheduleContent> contents,
        IEnumerable<Guid> others)
    {
        var ids = contents.SelectMany(c => c.Slots.Select(s => s.ShowId).Concat(c.Exceptions.Select(e => e.ShowId)))
            .OfType<Guid>().Concat(others).Distinct().ToList();
        return db.Shows.IgnoreQueryFilters().Where(s => ids.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
    }

    private static Guid UserId(HttpContext context) =>
        context.Features.GetRequiredFeature<SignedInUser>().UserId;

    private static IResult Done(string? error) => error is null ? Results.NoContent() : ToProblem(error);

    private static IResult ToProblem(string code) => ApiErrors.Problem(
        code switch
        {
            ScheduleErrors.NotFound => StatusCodes.Status404NotFound,
            ScheduleErrors.Invalid => StatusCodes.Status400BadRequest,
            _ => StatusCodes.Status409Conflict,
        },
        code);
}
