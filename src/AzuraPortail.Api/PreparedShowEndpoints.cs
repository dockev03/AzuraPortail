using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Playout;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Music;
using AzuraPortail.Infrastructure.Playout;
using AzuraPortail.Infrastructure.Segments;
using Microsoft.AspNetCore.Http.Features;

namespace AzuraPortail.Api;

/// <summary>Émissions voice-trackées préparées (VT-06, VT-07). Les droits sont contrôlés par le service.</summary>
public static class PreparedShowEndpoints
{
    public sealed record SlotList(IReadOnlyList<PreparedSlot> Slots);

    public sealed record CreateRequest(DateOnly Date, Guid BlockKey);

    public sealed record AddTitleRequest(int Revision, Guid? AfterId, Guid TrackId, bool Confirm = false);

    public sealed record ReplaceTitleRequest(int Revision, Guid TrackId, bool Confirm = false);

    public sealed record MoveRequest(int Revision, int Step, bool Confirm = false);

    public sealed record AddVoiceRequest(int Revision, Guid AfterId, Guid SoundId, VoiceMix? Mix = null);

    public sealed record MixRequest(int Revision, VoiceMix? Mix = null);

    public static void MapPreparedShows(this IEndpointRouteBuilder routes)
    {
        var shows = routes.MapGroup("/api/prepared-shows");

        shows.MapGet("", async (HttpContext context, PreparedShowService service, CancellationToken cancellationToken) =>
            new SlotList(await service.SlotsAsync(Actor(context), cancellationToken))).RequireActiveAccount();

        shows.MapPost("", async (
            CreateRequest request, HttpContext context, PreparedShowService service,
            CancellationToken cancellationToken) =>
        {
            var result = await service.CreateAsync(Actor(context), request.Date, request.BlockKey, cancellationToken);
            return result.Error is { } error ? Problem(error) : Results.Ok(new { Id = result.Value });
        }).RequireActiveAccount();

        shows.MapGet("/{id:guid}", async (
            Guid id, HttpContext context, PreparedShowService service, CancellationToken cancellationToken) =>
            await service.GetAsync(Actor(context), id, cancellationToken) is { } view
                ? Results.Ok(view)
                : Problem(PreparedErrors.NotFound)).RequireActiveAccount();

        shows.MapDelete("/{id:guid}", async (
            Guid id, HttpContext context, PreparedShowService service, CancellationToken cancellationToken) =>
            Done(await service.DeleteAsync(Actor(context), id, cancellationToken))).RequireActiveAccount();

        shows.MapPost("/{id:guid}/titles", async (
            Guid id, AddTitleRequest r, HttpContext context, PreparedShowService service,
            CancellationToken cancellationToken) =>
            Done(await service.AddTitleAsync(
                Actor(context), id, r.Revision, r.AfterId, r.TrackId, r.Confirm, cancellationToken)))
            .RequireActiveAccount();

        shows.MapPut("/{id:guid}/titles/{itemId:guid}", async (
            Guid id, Guid itemId, ReplaceTitleRequest r, HttpContext context, PreparedShowService service,
            CancellationToken cancellationToken) =>
            Done(await service.ReplaceTitleAsync(
                Actor(context), id, r.Revision, itemId, r.TrackId, r.Confirm, cancellationToken)))
            .RequireActiveAccount();

        shows.MapPost("/{id:guid}/titles/{itemId:guid}/move", async (
            Guid id, Guid itemId, MoveRequest r, HttpContext context, PreparedShowService service,
            CancellationToken cancellationToken) =>
            Done(await service.MoveTitleAsync(
                Actor(context), id, r.Revision, itemId, r.Step, r.Confirm, cancellationToken)))
            .RequireActiveAccount();

        shows.MapDelete("/{id:guid}/titles/{itemId:guid}", async (
            Guid id, Guid itemId, int revision, bool? confirm, HttpContext context, PreparedShowService service,
            CancellationToken cancellationToken) =>
            Done(await service.RemoveAsync(
                Actor(context), id, revision, itemId, voice: false, confirm == true, cancellationToken)))
            .RequireActiveAccount();

        shows.MapPost("/{id:guid}/voices", async (
            Guid id, AddVoiceRequest r, HttpContext context, PreparedShowService service,
            CancellationToken cancellationToken) =>
            Done(await service.AddVoiceAsync(
                Actor(context), id, r.Revision, r.AfterId, r.SoundId, r.Mix, cancellationToken)))
            .RequireActiveAccount();

        shows.MapPut("/{id:guid}/voices/{itemId:guid}", async (
            Guid id, Guid itemId, MixRequest r, HttpContext context, PreparedShowService service,
            CancellationToken cancellationToken) =>
            Done(await service.SetVoiceAsync(Actor(context), id, r.Revision, itemId, r.Mix, cancellationToken)))
            .RequireActiveAccount();

        shows.MapDelete("/{id:guid}/voices/{itemId:guid}", async (
            Guid id, Guid itemId, int revision, HttpContext context, PreparedShowService service,
            CancellationToken cancellationToken) =>
            Done(await service.RemoveAsync(
                Actor(context), id, revision, itemId, voice: true, confirm: false, cancellationToken)))
            .RequireActiveAccount();
    }

    private static IResult Done(string? error) => error is null ? Results.NoContent() : Problem(error);

    private static IResult Problem(string code) => ApiErrors.Problem(
        code switch
        {
            PreparedErrors.NotFound or PreparedErrors.SoundNotFound => StatusCodes.Status404NotFound,
            VoiceTrackService.SongsForbidden => StatusCodes.Status403Forbidden,
            PreparedErrors.Changed or PreparedErrors.Exists or PreparedErrors.TooLate
                or PreparedErrors.VoiceAffected => StatusCodes.Status409Conflict,
            PlayoutErrors.Unreachable => StatusCodes.Status503ServiceUnavailable,
            _ => StatusCodes.Status422UnprocessableEntity,
        },
        code);

    private static SegmentActor Actor(HttpContext context)
    {
        var user = context.Features.GetRequiredFeature<SignedInUser>();
        return new(user.UserId, user.Rights);
    }
}
