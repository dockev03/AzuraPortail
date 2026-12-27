using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Playout;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using AzuraPortail.Infrastructure.Segments;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Api;

public static class VoiceTrackEndpoints
{
    public sealed record VoiceTrackView(
        Guid Id, Guid SoundId, Guid VersionId, string Title, DateOnly Date, TimeOnly Time, DateOnly ValidTo,
        DayOfWeek[] Days, DateTimeOffset? CancelledAt, string? LastOutcome, bool CanCancel,
        string? PreviousSong, string? NextSong, string? Issue, VoiceMix? Mix);

    public sealed record VoiceTrackList(IReadOnlyList<VoiceTrackView> Items, bool CanChain);

    public static void MapVoiceTracks(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/voice-tracks");
        group.MapGet("", async (HttpContext context, PortalDbContext db, CancellationToken cancellationToken) =>
        {
            var actor = Actor(context);
            var shows = await db.Shows.Select(s => s.Id).ToListAsync(cancellationToken);
            var allowed = shows.Where(id => VoiceTrackService.CanSchedule(actor, id)).ToArray();
            var managed = allowed.Where(id => SegmentService.CanPlaceStrict(actor, id)).ToArray();
            var items = await db.VoiceTracks.AsNoTracking().Where(v => allowed.Contains(v.ShowId))
                .OrderBy(v => v.CancelledAt != null).ThenByDescending(v => v.Date).ThenBy(v => v.Time)
                .Take(200).Select(v => new VoiceTrackView(
                    v.Id, v.AudioAssetId, v.AudioVersionId, v.Title, v.Date, v.Time, v.ValidTo, v.Days, v.CancelledAt,
                    db.PlayoutItems.Where(i => i.VoiceTrackId == v.Id && i.SettledAt != null)
                        .OrderByDescending(i => i.DueAt).Select(i => i.Status).FirstOrDefault(),
                    v.CancelledAt == null && (managed.Contains(v.ShowId)
                        || db.AudioAssets.Any(a => a.Id == v.AudioAssetId && a.OwnerId == actor.UserId)),
                    db.Tracks.Where(t => t.Id == v.PreviousTrackId)
                        .Select(t => t.Artist == "" ? t.Title : t.Artist + " - " + t.Title).FirstOrDefault(),
                    db.Tracks.Where(t => t.Id == v.NextTrackId)
                        .Select(t => t.Artist == "" ? t.Title : t.Artist + " - " + t.Title).FirstOrDefault(),
                    db.PlayoutItems.Where(i => i.VoiceTrackId == v.Id && i.SettledAt == null && i.Issue != null)
                        .OrderBy(i => i.DueAt).Select(i => i.Issue).FirstOrDefault(),
                    v.Mix))
                .ToListAsync(cancellationToken);
            return Results.Ok(new VoiceTrackList(items, VoiceTrackService.CanChain(actor)));
        }).RequireActiveAccount();

        group.MapPost("/check", async (
            VoiceTrackRequest request, HttpContext context, VoiceTrackService service, CancellationToken cancellationToken) =>
        {
            var result = await service.CheckAsync(Actor(context), request, cancellationToken);
            return result.Error is { } error ? Problem(error) : Results.Ok(result.Value);
        }).RequireActiveAccount();

        group.MapPost("", async (
            VoiceTrackRequest request, HttpContext context, VoiceTrackService service, CancellationToken cancellationToken) =>
        {
            var result = await service.CreateAsync(Actor(context), request, cancellationToken);
            return result.Error is { } error ? Problem(error) : Results.NoContent();
        }).RequireActiveAccount();

        group.MapDelete("/{id:guid}", async (
            Guid id, HttpContext context, VoiceTrackService service, CancellationToken cancellationToken) =>
        {
            try
            {
                return await service.CancelAsync(Actor(context), id, cancellationToken)
                    ? Results.NoContent() : Problem(PlayoutErrors.NotFound);
            }
            catch (PlayoutException exception)
            {
                return SegmentEndpoints.ToProblem(exception.Code);
            }
        }).RequireActiveAccount();
    }

    private static IResult Problem(string code) =>
        ApiErrors.Problem(
            code switch
            {
                PlayoutErrors.NotFound => StatusCodes.Status404NotFound,
                VoiceTrackService.SongsForbidden => StatusCodes.Status403Forbidden,
                _ => StatusCodes.Status422UnprocessableEntity,
            },
            code);

    private static SegmentActor Actor(HttpContext context)
    {
        var user = context.Features.GetRequiredFeature<SignedInUser>();
        return new(user.UserId, user.Rights);
    }
}
