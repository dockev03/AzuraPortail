using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Music;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Music;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Api;

/// <summary>Écarts (MUS-03), heures types et titres prévus sur 48 h (MUS-04).</summary>
public static class ClockEndpoints
{
    /// <param name="Slots">Catégories dans l'ordre. Nulle : catégorie supprimée, à remplacer.</param>
    public sealed record ClockView(Guid Id, string Name, IReadOnlyList<Guid?> Slots, bool InUse);

    public sealed record RulesView(int TitleMinutes, int ArtistMinutes, int AlbumMinutes);

    public sealed record ListView(IReadOnlyList<ClockView> Clocks, RulesView Rules, bool CanWrite);

    public sealed record ClockRequest(string Name, Guid[] Slots);

    public sealed record RestRequest(int? Minutes);

    public sealed record PinRequest(Guid TrackId);

    /// <param name="At">Heure estimée, à l'heure de la station.</param>
    /// <param name="Status">Statut dans le plan, nul pour un essai ou un emplacement vide.</param>
    public sealed record PickView(
        Guid? Id,
        int Position,
        Guid? CategoryId,
        string? Category,
        Guid? TrackId,
        string? Title,
        string? Artist,
        DateTimeOffset At,
        bool Reserve,
        string Relaxed,
        string? Gap,
        DateTimeOffset? LastPlayedAt,
        int Candidates,
        int Eligible,
        bool Pinned,
        bool PinLost,
        string? Status);

    public sealed record HourView(
        Guid Id, DateTimeOffset Start, DateTimeOffset End, string Clock, bool CanEdit, IReadOnlyList<PickView> Picks);

    public sealed record PlanView(DateOnly Today, IReadOnlyList<HourView> Hours, bool CanWrite);

    public static void MapClocks(this IEndpointRouteBuilder routes)
    {
        var music = routes.MapGroup("/api/music");
        MapTemplates(music.MapGroup("/clocks"));
        MapRules(music);
        MapPlan(music.MapGroup("/plan"));
    }

    private static void MapTemplates(RouteGroupBuilder clocks)
    {
        clocks.MapGet("", async (
            HttpContext context, PortalDbContext db, ClockEditor editor, CancellationToken cancellationToken) =>
        {
            var used = await editor.UsedAsync(cancellationToken);
            var all = await db.MusicClocks.AsNoTracking().Include(c => c.Slots).OrderBy(c => c.Name)
                .ToListAsync(cancellationToken);
            var rules = await db.RotationRules.AsNoTracking().FirstOrDefaultAsync(cancellationToken);
            return new ListView(
                [.. all.Select(c => new ClockView(
                    c.Id, c.Name, [.. c.Slots.OrderBy(s => s.Position).Select(s => s.CategoryId)],
                    used.Contains(c.Id)))],
                new(
                    rules?.TitleMinutes ?? RotationRule.DefaultTitleMinutes,
                    rules?.ArtistMinutes ?? RotationRule.DefaultArtistMinutes,
                    rules?.AlbumMinutes ?? RotationRule.DefaultAlbumMinutes),
                CanWrite(context));
        }).RequireReadSomewhere(PortalAction.MusicLibrary);

        clocks.MapPost("", async (
            ClockRequest request, PortalDbContext db, ClockEditor editor, CancellationToken cancellationToken) =>
        {
            if (await db.FirstStationIdAsync(cancellationToken) is not { } stationId)
            {
                return ToProblem(ClockErrors.NotFound);
            }

            var (error, id) = await editor.CreateAsync(stationId, request.Name, request.Slots, cancellationToken);
            return error is null ? Results.Ok(new { Id = id }) : ToProblem(error);
        }).RequireAccess(PortalAction.MusicLibrary, AccessLevel.Write);

        clocks.MapPut("/{id:guid}", async (
            Guid id, ClockRequest request, ClockEditor editor, CancellationToken cancellationToken) =>
            Done(await editor.UpdateAsync(id, request.Name, request.Slots, cancellationToken)))
            .RequireAccess(PortalAction.MusicLibrary, AccessLevel.Write);

        clocks.MapDelete("/{id:guid}", async (Guid id, ClockEditor editor, CancellationToken cancellationToken) =>
            Done(await editor.DeleteAsync(id, cancellationToken)))
            .RequireAccess(PortalAction.MusicLibrary, AccessLevel.Write);

        clocks.MapGet("/{id:guid}/preview", async (
            Guid id, PortalDbContext db, ClockPlanner planner, TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            if (await db.FirstStationIdAsync(cancellationToken) is not { } stationId
                || await planner.PreviewAsync(stationId, id, cancellationToken) is not { } preview)
            {
                return ToProblem(ClockErrors.NotFound);
            }

            var clock = await SegmentEndpoints.ClockAsync(db, timeProvider, cancellationToken);
            var categories = await CategoriesAsync(db, cancellationToken);
            return Results.Ok(preview.Picks.Select(p =>
            {
                var track = p.Track is null ? null : preview.Tracks[p.Track.TrackId];
                return new PickView(
                    null, p.Position, p.CategoryId, Name(categories, p.CategoryId), track?.Id, track?.Title,
                    track?.Artist, clock.ToLocal(p.At), p.Reserve, p.Relaxed, p.Gap, Local(clock, p.LastPlayedAt),
                    p.Candidates, p.Eligible, p.Pinned, false, null);
            }));
        }).RequireReadSomewhere(PortalAction.MusicLibrary);
    }

    private static void MapRules(RouteGroupBuilder music)
    {
        music.MapPut("/rotation-rules", async (
            RulesView request, PortalDbContext db, ClockEditor editor, CancellationToken cancellationToken) =>
            Done(await db.FirstStationIdAsync(cancellationToken) is { } stationId
                ? await editor.SaveRulesAsync(
                    stationId, request.TitleMinutes, request.ArtistMinutes, request.AlbumMinutes, cancellationToken)
                : ClockErrors.NotFound))
            .RequireAccess(PortalAction.MusicLibrary, AccessLevel.Write);

        music.MapPut("/categories/{id:guid}/rest", async (
            Guid id, RestRequest request, ClockEditor editor, CancellationToken cancellationToken) =>
            Done(await editor.SaveCategoryRestAsync(id, request.Minutes, cancellationToken)))
            .RequireAccess(PortalAction.MusicLibrary, AccessLevel.Write);

        music.MapGet("/tracks/{id:guid}/forbidden", async (
            Guid id, PortalDbContext db, CancellationToken cancellationToken) =>
            await db.TrackForbiddenWindows.AsNoTracking().Where(w => w.TrackId == id)
                .OrderBy(w => w.Start).ThenBy(w => w.Id)
                .Select(w => new ForbiddenWindow(w.Days, w.Start, w.End))
                .ToListAsync(cancellationToken))
            .RequireReadSomewhere(PortalAction.MusicLibrary);

        music.MapPut("/tracks/{id:guid}/forbidden", async (
            Guid id, ForbiddenWindow[] request, ClockEditor editor, CancellationToken cancellationToken) =>
            Done(await editor.SaveForbiddenAsync(id, request, cancellationToken)))
            .RequireAccess(PortalAction.MusicLibrary, AccessLevel.Write);
    }

    private static void MapPlan(RouteGroupBuilder plan)
    {
        plan.MapGet("", async (
            HttpContext context, PortalDbContext db, TimeProvider timeProvider, CancellationToken cancellationToken) =>
        {
            var clock = await SegmentEndpoints.ClockAsync(db, timeProvider, cancellationToken);
            var now = clock.UtcNow;
            var hours = await db.ClockHours.AsNoTracking().Include(h => h.Picks)
                .Where(h => h.EndsAt > now).OrderBy(h => h.StartsAt)
                .ToListAsync(cancellationToken);
            var picks = hours.SelectMany(h => h.Picks).ToList();
            var trackIds = picks.Select(p => p.TrackId).OfType<Guid>().Distinct().ToList();
            var tracks = await db.Tracks.AsNoTracking().Where(t => trackIds.Contains(t.Id))
                .Select(t => new { t.Id, t.Title, t.Artist })
                .ToDictionaryAsync(t => t.Id, cancellationToken);
            var itemIds = picks.Select(p => p.PlayoutItemId).OfType<Guid>().ToList();
            var items = await db.PlayoutItems.AsNoTracking().Where(i => itemIds.Contains(i.Id))
                .ToDictionaryAsync(i => i.Id, i => i.Status, cancellationToken);
            var clocks = await db.MusicClocks.IgnoreQueryFilters().AsNoTracking()
                .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
            var categories = await CategoriesAsync(db, cancellationToken);
            return new PlanView(
                clock.Today,
                [.. hours.Select(h => new HourView(
                    h.Id, clock.ToLocal(h.StartsAt), clock.ToLocal(h.EndsAt), clocks.GetValueOrDefault(h.ClockId, ""),
                    h.StartsAt >= now + ClockPlanner.Settled,
                    [.. h.Picks.OrderBy(p => p.Position).Select(p =>
                    {
                        var track = p.TrackId is { } id ? tracks.GetValueOrDefault(id) : null;
                        return new PickView(
                            p.Id, p.Position, p.CategoryId, Name(categories, p.CategoryId), p.TrackId, track?.Title,
                            track?.Artist, clock.ToLocal(p.EstimatedAt), p.Reserve, p.Relaxed, p.Gap,
                            Local(clock, p.LastPlayedAt), p.Candidates, p.Eligible, p.Pinned, p.PinLost,
                            p.PlayoutItemId is { } item && items.TryGetValue(item, out var status) ? status : null);
                    })]))],
                CanWrite(context));
        }).RequireReadSomewhere(PortalAction.MusicLibrary);

        plan.MapPost("/hours/{id:guid}/regenerate", async (
            Guid id, PortalDbContext db, ClockPlanner planner, CancellationToken cancellationToken) =>
            Done(await db.FirstStationIdAsync(cancellationToken) is { } stationId
                ? await planner.RegenerateAsync(stationId, id, cancellationToken)
                : ClockErrors.NotFound))
            .RequireAccess(PortalAction.MusicLibrary, AccessLevel.Write);

        plan.MapPut("/picks/{id:guid}", async (
            Guid id, PinRequest request, PortalDbContext db, ClockPlanner planner,
            CancellationToken cancellationToken) =>
            Done(await db.FirstStationIdAsync(cancellationToken) is { } stationId
                ? await planner.PinAsync(stationId, id, request.TrackId, cancellationToken)
                : ClockErrors.NotFound))
            .RequireAccess(PortalAction.MusicLibrary, AccessLevel.Write);

        plan.MapDelete("/picks/{id:guid}", async (
            Guid id, PortalDbContext db, ClockPlanner planner, CancellationToken cancellationToken) =>
            Done(await db.FirstStationIdAsync(cancellationToken) is { } stationId
                ? await planner.ReleaseAsync(stationId, id, cancellationToken)
                : ClockErrors.NotFound))
            .RequireAccess(PortalAction.MusicLibrary, AccessLevel.Write);
    }

    private static Task<Dictionary<Guid, string>> CategoriesAsync(
        PortalDbContext db, CancellationToken cancellationToken) =>
        db.MusicCategories.IgnoreQueryFilters().AsNoTracking()
            .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

    private static string? Name(Dictionary<Guid, string> names, Guid? id) =>
        id is { } key ? names.GetValueOrDefault(key) : null;

    private static DateTimeOffset? Local(StationClock clock, DateTimeOffset? at) =>
        at is { } value ? clock.ToLocal(value) : null;

    private static bool CanWrite(HttpContext context) =>
        context.Features.GetRequiredFeature<SignedInUser>().Rights
            .Allows(PortalAction.MusicLibrary, AccessLevel.Write);

    private static IResult Done(string? error) => error is null ? Results.NoContent() : ToProblem(error);

    private static IResult ToProblem(string code) => ApiErrors.Problem(
        code switch
        {
            ClockErrors.NotFound => StatusCodes.Status404NotFound,
            ClockErrors.Invalid => StatusCodes.Status400BadRequest,
            _ => StatusCodes.Status409Conflict,
        },
        code);
}
