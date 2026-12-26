using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Music;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Music;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Api;

/// <summary>Playlists et poids de rotation (MUS-02).</summary>
public static class PlaylistEndpoints
{
    /// <param name="Forecast">Faux : une règle que la prévision ignore.</param>
    /// <param name="Share">Chance d'être tirée dans la rotation générale hors programmation, nulle sinon.</param>
    public sealed record PlaylistView(
        Guid Id,
        string Name,
        string Type,
        string Source,
        int Weight,
        bool Enabled,
        bool Jingle,
        bool Attached,
        Guid? CategoryId,
        string? FeedError,
        DateTimeOffset? FedAt,
        int Tracks,
        int FolderTracks,
        bool Scheduled,
        bool Forecast,
        double? Share);

    public sealed record ListView(IReadOnlyList<PlaylistView> Items, bool CanWrite);

    public sealed record CreateRequest(string Name, int Weight);

    public sealed record UpdateRequest(PlaylistSettings Settings, PlaylistSettings Seen);

    public sealed record FeedRequest(Guid? CategoryId);

    public static void MapPlaylists(this IEndpointRouteBuilder routes)
    {
        var playlists = routes.MapGroup("/api/music/playlists");

        playlists.MapGet("", async (
            HttpContext context, PortalDbContext db, CancellationToken cancellationToken) =>
        {
            var all = await db.Playlists.AsNoTracking().OrderBy(p => p.Name).ToListAsync(cancellationToken);
            var members = await db.Tracks.AsNoTracking()
                .Where(t => t.RetiredAt == null)
                .Select(t => new { t.PlaylistIds, t.FolderPlaylistIds })
                .ToListAsync(cancellationToken);
            var direct = members.SelectMany(m => m.PlaylistIds.Union(m.FolderPlaylistIds))
                .CountBy(id => id).ToDictionary();
            var folder = members.SelectMany(m => m.FolderPlaylistIds).CountBy(id => id).ToDictionary();
            var general = all
                .Where(p => p is { Enabled: true, Jingle: false, Schedule.Count: 0 } && Rotation.IsForecast(p)
                    && direct.ContainsKey(p.AzuraCastId))
                .ToList();
            double weights = general.Sum(p => p.Weight);
            var canWrite = context.Features.GetRequiredFeature<SignedInUser>().Rights
                .Allows(PortalAction.MusicLibrary, AccessLevel.Write);

            return Results.Ok(new ListView(
                [.. all.Select(p => new PlaylistView(
                    p.Id, p.Name, p.Type, p.Source, p.Weight, p.Enabled, p.Jingle, p.Attached, p.CategoryId,
                    p.FeedError, p.FedAt,
                    direct.GetValueOrDefault(p.AzuraCastId),
                    folder.GetValueOrDefault(p.AzuraCastId),
                    p.Schedule.Count > 0,
                    Rotation.IsForecast(p),
                    general.Contains(p) && weights > 0 ? p.Weight / weights : null))],
                canWrite));
        }).RequireReadSomewhere(PortalAction.MusicLibrary);

        playlists.MapPost("", async (
            CreateRequest request, PortalDbContext db, PlaylistEditor editor, CancellationToken cancellationToken) =>
        {
            if (await db.FirstStationIdAsync(cancellationToken) is not { } stationId)
            {
                return Problem(PlaylistErrors.NotFound);
            }

            var result = await editor.CreateAsync(stationId, request.Name, request.Weight, cancellationToken);
            return result.Error is null ? Results.Ok(new { result.Id }) : Problem(result.Error);
        }).RequireAccess(PortalAction.MusicLibrary, AccessLevel.Write);

        playlists.MapPut("/{id:guid}", async (
            Guid id,
            UpdateRequest request,
            PortalDbContext db,
            PlaylistEditor editor,
            CancellationToken cancellationToken) =>
        {
            if (request.Settings is null || request.Seen is null
                || await db.FirstStationIdAsync(cancellationToken) is not { } stationId)
            {
                return ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest);
            }

            return Done(await editor.UpdateAsync(stationId, id, request.Settings, request.Seen, cancellationToken));
        }).RequireAccess(PortalAction.MusicLibrary, AccessLevel.Write);

        foreach (var (path, attached) in new[] { ("/{id:guid}/attach", true), ("/{id:guid}/detach", false) })
        {
            playlists.MapPost(path, async (
                Guid id, PortalDbContext db, PlaylistEditor editor, CancellationToken cancellationToken) =>
                await db.FirstStationIdAsync(cancellationToken) is { } stationId
                    ? Done(await editor.AttachAsync(stationId, id, attached, cancellationToken))
                    : Problem(PlaylistErrors.NotFound))
                .RequireAccess(PortalAction.MusicLibrary, AccessLevel.Write);
        }

        playlists.MapGet("/{id:guid}/feed", async (
            Guid id,
            Guid categoryId,
            PortalDbContext db,
            PlaylistEditor editor,
            CancellationToken cancellationToken) =>
        {
            if (await db.FirstStationIdAsync(cancellationToken) is not { } stationId)
            {
                return Problem(PlaylistErrors.NotFound);
            }

            var (preview, error) = await editor.PreviewFeedAsync(stationId, id, categoryId, cancellationToken);
            return error is null ? Results.Ok(preview) : Problem(error);
        }).RequireAccess(PortalAction.MusicLibrary, AccessLevel.Write);

        playlists.MapPut("/{id:guid}/feed", async (
            Guid id,
            FeedRequest request,
            PortalDbContext db,
            PlaylistEditor editor,
            CancellationToken cancellationToken) =>
            await db.FirstStationIdAsync(cancellationToken) is { } stationId
                ? Done(await editor.SetFeedAsync(stationId, id, request.CategoryId, cancellationToken))
                : Problem(PlaylistErrors.NotFound))
            .RequireAccess(PortalAction.MusicLibrary, AccessLevel.Write);
    }

    private static IResult Done(string? error) => error is null ? Results.NoContent() : Problem(error);

    private static IResult Problem(string error) => ApiErrors.Problem(
        error switch
        {
            PlaylistErrors.NotFound => StatusCodes.Status404NotFound,
            PlaylistErrors.Invalid or LibraryErrors.UnknownCategory => StatusCodes.Status400BadRequest,
            PlaylistErrors.NameTaken or PlaylistErrors.Changed or PlaylistErrors.NotAttached
                or PlaylistErrors.NotSongs or PlaylistErrors.CategoryUsed => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status503ServiceUnavailable, // AzuraCast : rien n'a été changé.
        },
        error);
}
