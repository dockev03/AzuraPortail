using AzuraPortail.Api.Accounts;
using AzuraPortail.Core;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Segments;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Branding;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Shows;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Api;

public static class ShowEndpoints
{
    private const int MaxMembers = 100;

    public sealed record ShowRequest(
        string Name,
        string Kind = ShowKind.Program,
        bool IsActive = true,
        int? ExpectedSeconds = null,
        string? Description = null,
        string ReviewMode = Core.Segments.ReviewMode.Review,
        int? ValidityHours = null);

    public sealed record MemberView(Guid UserId, Role Role, string? Name = null);

    public sealed record MembersRequest(MemberView[] Members);

    /// <summary><paramref name="CanDeposit"/> : l'appelant peut y déposer un son.</summary>
    public sealed record ShowView(
        Guid Id,
        string Name,
        string Kind,
        bool IsActive,
        string? Image,
        IReadOnlyList<MemberView> Members,
        bool CanDeposit,
        int? ExpectedSeconds,
        string? Description,
        string ReviewMode,
        bool CanPlaceStrict,
        int? ValidityHours);

    public static void MapShows(this IEndpointRouteBuilder routes)
    {
        var shows = routes.MapGroup("/api/shows");

        shows.MapGet("", async (HttpContext context, PortalDbContext db, CancellationToken cancellationToken) =>
        {
            var rights = context.Features.GetRequiredFeature<SignedInUser>().Rights;
            var all = await db.Shows.AsNoTracking().OrderBy(s => s.Name).ThenBy(s => s.Id)
                .ToListAsync(cancellationToken);
            return await ViewsAsync(db, rights, [.. all.Where(s => rights.CanSeeShow(s.Id))], cancellationToken);
        }).RequireActiveAccount();

        // Émission d'un autre : même réponse que si elle n'existait pas.
        shows.MapGet("/{id:guid}", async (
            Guid id,
            HttpContext context,
            PortalDbContext db,
            CancellationToken cancellationToken) =>
        {
            var rights = context.Features.GetRequiredFeature<SignedInUser>().Rights;
            return rights.CanSeeShow(id)
                && await db.Shows.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, cancellationToken) is { } show
                    ? Results.Ok((await ViewsAsync(db, rights, [show], cancellationToken))[0])
                    : NotFound();
        }).RequireActiveAccount();

        shows.MapGet("/{id:guid}/image", async (
            Guid id,
            HttpContext context,
            PortalDbContext db,
            CancellationToken cancellationToken) =>
        {
            if (!context.Features.GetRequiredFeature<SignedInUser>().Rights.CanSeeShow(id)
                || await db.ShowImages.AsNoTracking().SingleOrDefaultAsync(i => i.ShowId == id, cancellationToken)
                    is not { } image)
            {
                return NotFound();
            }

            context.Response.Headers.CacheControl = "private, no-cache";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.Bytes(image.Data, image.ContentType, entityTag: new($"\"{image.Hash}\""));
        }).RequireActiveAccount();

        shows.MapPost("", async (
            ShowRequest request,
            PortalDbContext db,
            AuditLog audit,
            CancellationToken cancellationToken) =>
        {
            if (!IsValid(request))
            {
                return Invalid();
            }

            var show = new Show
            {
                StationId = await db.Stations.Select(s => s.Id).SingleAsync(cancellationToken),
                Name = request.Name.Trim(),
                Kind = request.Kind,
                IsActive = request.IsActive,
                ExpectedSeconds = request.ExpectedSeconds,
                Description = Clean(request.Description),
                ReviewMode = request.ReviewMode,
                ValidityHours = request.ValidityHours,
            };
            db.Shows.Add(show);
            audit.Add(
                show.StationId, AuditActions.ShowCreated, "show", show.Id, show.Name, after: Snapshot(show));
            await db.SaveChangesAsync(cancellationToken);
            return Results.Created(
                $"/api/shows/{show.Id}",
                new ShowView(
                    show.Id, show.Name, show.Kind, show.IsActive, null, [], false, show.ExpectedSeconds,
                    show.Description, show.ReviewMode, true,
                    show.ValidityHours));
        }).RequireAccess(PortalAction.ManageSettings, AccessLevel.Write);

        shows.MapPut("/{id:guid}", async (
            Guid id,
            ShowRequest request,
            PortalDbContext db,
            AuditLog audit,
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

            var before = Snapshot(show);
            show.Name = request.Name.Trim();
            show.Kind = request.Kind;
            show.IsActive = request.IsActive;
            show.ExpectedSeconds = request.ExpectedSeconds;
            show.Description = Clean(request.Description);
            show.ReviewMode = request.ReviewMode;
            show.ValidityHours = request.ValidityHours;
            var after = Snapshot(show);
            if (before != after)
            {
                audit.Add(show.StationId, AuditActions.ShowUpdated, "show", show.Id, show.Name, before, after);
            }

            await db.SaveChangesAsync(cancellationToken);
            return Results.NoContent();
        }).RequireAccess(PortalAction.ManageSettings, AccessLevel.Write);

        // Ajouter une personne lui donne un rôle : même protection que la gestion des comptes.
        shows.MapPut("/{id:guid}/members", async (
            Guid id,
            MembersRequest request,
            AccountService accounts,
            CancellationToken cancellationToken) =>
        {
            if (request.Members.Length > MaxMembers)
            {
                return Invalid();
            }

            var error = await accounts.SetShowMembersAsync(
                id, [.. request.Members.Select(m => (m.UserId, m.Role))], cancellationToken);
            return error is null ? Results.NoContent() : AccountEndpoints.ToProblem(error.Value);
        }).RequireAccess(PortalAction.ManageSettings, AccessLevel.Write).RequireRecentCode();

        // Le fichier est le corps de la requête. Son type est établi par le décodage, pas par l'en-tête.
        shows.MapPut("/{id:guid}/image", async (
            Guid id,
            HttpRequest request,
            PortalDbContext db,
            ShowSheets sheets,
            CancellationToken cancellationToken) =>
        {
            if (await db.Shows.SingleOrDefaultAsync(s => s.Id == id, cancellationToken) is not { } show)
            {
                return NotFound();
            }

            if (await RequestBody.ReadAsync(request, LogoImage.MaxBytes, cancellationToken) is not { } file)
            {
                return ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.ImageTooLarge);
            }

            return await sheets.SetImageAsync(show, file, cancellationToken) switch
            {
                null => Results.NoContent(),
                ImageError.TooLarge => ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.ImageTooLarge),
                _ => ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidPicture),
            };
        }).RequireAccess(PortalAction.ManageSettings, AccessLevel.Write);

        shows.MapDelete("/{id:guid}/image", async (
            Guid id,
            PortalDbContext db,
            ShowSheets sheets,
            CancellationToken cancellationToken) =>
        {
            if (await db.Shows.SingleOrDefaultAsync(s => s.Id == id, cancellationToken) is not { } show)
            {
                return NotFound();
            }

            await sheets.RemoveImageAsync(show, cancellationToken);
            return Results.NoContent();
        }).RequireAccess(PortalAction.ManageSettings, AccessLevel.Write);
    }

    private static async Task<List<ShowView>> ViewsAsync(
        PortalDbContext db, EffectiveRights rights, IReadOnlyList<Show> shows, CancellationToken cancellationToken)
    {
        var ids = shows.Select(s => s.Id).ToList();
        var images = await db.ShowImages.Where(i => ids.Contains(i.ShowId))
            .ToDictionaryAsync(i => i.ShowId, i => i.Hash, cancellationToken);
        var members = (await db.RoleGrants
                .Where(g => g.ShowId != null && ids.Contains(g.ShowId.Value)
                    && (g.Role == Role.Host || g.Role == Role.Contributor))
                .Join(db.Users, g => g.UserId, u => u.Id, (g, u) => new { g.ShowId, g.UserId, g.Role, u.Name })
                .ToListAsync(cancellationToken))
            .OrderBy(m => m.Name, StringComparer.CurrentCulture).ThenBy(m => m.Role)
            .ToLookup(m => m.ShowId!.Value, m => new MemberView(m.UserId, m.Role, m.Name));
        return [.. shows.Select(s => new ShowView(
            s.Id,
            s.Name,
            s.Kind,
            s.IsActive,
            images.TryGetValue(s.Id, out var hash) ? $"/api/shows/{s.Id}/image?v={hash[..12]}" : null,
            [.. members[s.Id]],
            s.IsActive && rights.Allows(PortalAction.SubmitSegments, AccessLevel.Write, s.Id),
            s.ExpectedSeconds,
            s.Description,
            s.ReviewMode,
            rights.Allows(PortalAction.ApproveSegments, AccessLevel.Write, s.Id),
            s.ValidityHours))];
    }

    private static ShowSnapshot Snapshot(Show show) =>
        new(
            show.Name, show.Kind, show.IsActive, show.ExpectedSeconds, show.Description, show.ReviewMode,
            show.ValidityHours);

    private sealed record ShowSnapshot(
        string Name, string Kind, bool IsActive, int? ExpectedSeconds, string? Description, string ReviewMode,
        int? ValidityHours);

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static bool IsValid(ShowRequest request) =>
        request.Name.Trim().Length is > 0 and <= 200
        && request.Kind is ShowKind.Program or ShowKind.Segment
        && Core.Segments.ReviewMode.IsKnown(request.ReviewMode)
        && request.ValidityHours is null or (>= 1 and <= SegmentRules.MaxValidityHours)
        && !(request.Description?.Length > 2000)
        && (request.ExpectedSeconds is not { } seconds || (seconds > 0 && seconds <= AudioRules.MaxDuration.TotalSeconds));

    private static IResult Invalid() =>
        ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest);

    private static IResult NotFound() => ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound);
}
