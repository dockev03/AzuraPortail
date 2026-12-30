using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.Recordings;
using Microsoft.AspNetCore.Http.Features;

namespace AzuraPortail.Api;

/// <summary>Émissions enregistrées (PAD-01, PAD-02, PAD-04). Les droits sont contrôlés par le service.</summary>
public static class RecordingEndpoints
{
    public sealed record ListView(IReadOnlyList<RecordingListItem> Items);

    public sealed record CreateRequest(DateOnly Date, Guid BlockKey, string? Title = null);

    public sealed record RenameRequest(string? Title);

    public sealed record AdBreakRequest(bool AdBreakAfter);

    public sealed record OrderRequest(IReadOnlyList<Guid>? PartIds);

    public sealed record TracksRequest(IReadOnlyList<RecordingTrackInput>? Tracks);

    public sealed record VersionRequest(Guid VersionId);

    public sealed record PartView(
        Guid Id, int Position, bool AdBreakAfter, string? Status, string? Rejection, string? FileName,
        int? DurationMs, Guid? VersionId, IReadOnlyList<AudioEndpoints.VersionView> Versions,
        IReadOnlyList<string> Warnings, long? ReceivedBytes, long? SizeBytes,
        IReadOnlyList<RecordingTrackView> Tracks, DateTimeOffset? ExpectedAt, bool WontAir, string? AirStatus,
        int? PlayedMs);

    public sealed record DetailView(
        Guid Id, string Show, string Title, DateTimeOffset Start, DateTimeOffset End, string Status,
        IReadOnlyList<string> Problems, DateTimeOffset FrozenAt, bool Frozen, bool CanWrite, int PartsMs,
        IReadOnlyList<PartView> Parts, IReadOnlyList<RecordingScreen> Screens, string State,
        bool FromStudio);

    public static void MapRecordings(this IEndpointRouteBuilder routes)
    {
        var shows = routes.MapGroup("/api/recorded-shows").RequireActiveAccount();

        shows.MapGet("", async (HttpContext context, RecordingService service, CancellationToken cancellationToken) =>
            new ListView(await service.ListAsync(Rights(context), cancellationToken)));

        shows.MapPost("", async (
            CreateRequest request, HttpContext context, RecordingService service,
            CancellationToken cancellationToken) =>
        {
            var (error, id) = await service.CreateAsync(
                Rights(context), request.Date, request.BlockKey, request.Title, cancellationToken);
            return error is null ? Results.Json(new { id }, statusCode: StatusCodes.Status201Created) : ToProblem(error);
        });

        shows.MapGet("/{id:guid}", async (
            Guid id, HttpContext context, RecordingService service, CancellationToken cancellationToken) =>
            await service.GetAsync(Rights(context), id, cancellationToken) is { } detail
                ? Results.Ok(View(detail))
                : ToProblem(RecordingErrors.NotFound));

        shows.MapPut("/{id:guid}", async (
            Guid id, RenameRequest request, HttpContext context, RecordingService service,
            CancellationToken cancellationToken) =>
            Done(await service.RenameAsync(Rights(context), id, request.Title, cancellationToken)));

        shows.MapDelete("/{id:guid}", async (
            Guid id, HttpContext context, RecordingService service, CancellationToken cancellationToken) =>
            Done(await service.DeleteAsync(Rights(context), id, cancellationToken)));

        shows.MapPost("/{id:guid}/parts", async (
            Guid id, HttpContext context, RecordingService service, CancellationToken cancellationToken) =>
        {
            var (error, part) = await service.AddPartAsync(Rights(context), id, cancellationToken);
            return error is null
                ? Results.Json(new { id = part }, statusCode: StatusCodes.Status201Created)
                : ToProblem(error);
        });

        shows.MapPut("/{id:guid}/parts/order", async (
            Guid id, OrderRequest request, HttpContext context, RecordingService service,
            CancellationToken cancellationToken) =>
            Done(await service.ReorderAsync(Rights(context), id, request.PartIds, cancellationToken)));

        shows.MapPut("/{id:guid}/parts/{partId:guid}", async (
            Guid id, Guid partId, AdBreakRequest request, HttpContext context, RecordingService service,
            CancellationToken cancellationToken) =>
            Done(await service.SetAdBreakAsync(
                Rights(context), id, partId, request.AdBreakAfter, cancellationToken)));

        shows.MapDelete("/{id:guid}/parts/{partId:guid}", async (
            Guid id, Guid partId, HttpContext context, RecordingService service,
            CancellationToken cancellationToken) =>
            Done(await service.RemovePartAsync(Rights(context), id, partId, cancellationToken)));

        shows.MapPut("/{id:guid}/parts/{partId:guid}/tracks", async (
            Guid id, Guid partId, TracksRequest request, HttpContext context, RecordingService service,
            CancellationToken cancellationToken) =>
            Done(await service.SetTracksAsync(Rights(context), id, partId, request.Tracks, cancellationToken)));

        shows.MapPut("/{id:guid}/parts/{partId:guid}/version", async (
            Guid id, Guid partId, VersionRequest request, HttpContext context, RecordingService service,
            CancellationToken cancellationToken) =>
            Done(await service.ChooseVersionAsync(
                Rights(context), id, partId, request.VersionId, cancellationToken)));

        // Jamais d'adresse publique : chaque écoute passe par le contrôle des droits.
        shows.MapGet("/{id:guid}/parts/{partId:guid}/preview", async (
            Guid id, Guid partId, Guid? version, HttpContext context, RecordingService service, AudioStorage storage,
            CancellationToken cancellationToken) =>
        {
            var file = await service.PreviewFileAsync(Rights(context), id, partId, version, cancellationToken);
            var path = file is { } found ? storage.PreviewPath(found) : null;
            if (!File.Exists(path))
            {
                return ToProblem(RecordingErrors.NotFound);
            }

            context.Response.Headers.CacheControl = "private, no-cache";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(path, "audio/mpeg", enableRangeProcessing: true);
        });
    }

    internal static IResult ToProblem(string error) => ApiErrors.Problem(
        error switch
        {
            RecordingErrors.NotFound => StatusCodes.Status404NotFound,
            RecordingErrors.Forbidden => StatusCodes.Status403Forbidden,
            RecordingErrors.Invalid => StatusCodes.Status400BadRequest,
            _ => StatusCodes.Status409Conflict,
        },
        error);

    private static IResult Done(string? error) => error is null ? Results.NoContent() : ToProblem(error);

    private static EffectiveRights Rights(HttpContext context) =>
        context.Features.GetRequiredFeature<SignedInUser>().Rights;

    private static DetailView View(RecordingDetail d) => new(
        d.Id, d.Show, d.Title, d.Start, d.End, d.Status, d.Problems, d.FrozenAt, d.Frozen, d.CanWrite, d.PartsMs,
        [.. d.Parts.Select(p => new PartView(
            p.Id, p.Position, p.AdBreakAfter, p.Status, p.Rejection, p.FileName, p.DurationMs, p.VersionId,
            [.. p.Versions.Select(AudioEndpoints.View)], p.Warnings, p.ReceivedBytes, p.SizeBytes, p.Tracks,
            p.ExpectedAt, p.WontAir, p.AirStatus, p.PlayedMs))],
        d.Screens, d.State, d.FromStudio);
}
