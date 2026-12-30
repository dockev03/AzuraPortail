using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Devices;
using AzuraPortail.Core.Plays;
using AzuraPortail.Core.Recordings;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Devices;
using AzuraPortail.Infrastructure.Recordings;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace AzuraPortail.Api.Devices;

/// <summary>Émissions enregistrées envoyées par AntennaLive (PAD-03) : voir docs/api/studio-v1.md.</summary>
public static class StudioRecordingEndpoints
{
    public sealed record TrackRequest(
        int OffsetMs, string Title, string? Artist = null, int? DurationMs = null, string? Isrc = null);

    public sealed record PartRequest(
        Guid PartId, int Position, string FileName, long Size, string Sha256, int DurationMs, bool AdBreakAfter,
        IReadOnlyList<TrackRequest> Tracks);

    public sealed record RecordingRequest(
        DateOnly Date, Guid BlockKey, IReadOnlyList<PartRequest> Parts, string? Title = null, Guid? Replaces = null);

    /// <param name="RecordingId">Nul : rien n'est déposé.</param>
    public sealed record SlotView(
        DateOnly Date, Guid BlockKey, string Show, DateTimeOffset Start, DateTimeOffset End, DateTimeOffset FrozenAt,
        bool Frozen, bool SlotGone, Guid? RecordingId, string? Title, bool FromStudio, string? Status, string? Air);

    public sealed record SlotsView(int Version, IReadOnlyList<SlotView> Slots);

    public sealed record PartView(
        Guid PartId, int Position, string Status, long Size, long Received, int? DurationMs,
        IReadOnlyList<string> Problems, DateTimeOffset? ExpectedAt, bool WontAir, string? Air, int? PlayedMs);

    public sealed record ScreenView(
        Guid PlanItemId, string Kind, DateTimeOffset DueAt, int DurationMs, int? AfterPosition,
        DateTimeOffset? ExpectedAt, bool Unplaced, string? Air);

    public sealed record RecordingView(
        int Version, Guid RecordingId, string Title, DateTimeOffset Start, DateTimeOffset End, string Status, string Air,
        IReadOnlyList<string> Problems, DateTimeOffset FrozenAt, bool Frozen, IReadOnlyList<PartView> Parts,
        IReadOnlyList<ScreenView> Screens);

    public sealed record UploadView(long Size, long Received, int ChunkSize);

    public static void MapStudioRecordings(this IEndpointRouteBuilder studio)
    {
        var recordings = studio.MapGroup("").RequireDevice(DeviceKind.AntennaLive);

        recordings.MapGet("/recordings", async (
            HttpContext context, StudioRecordings service, IOptions<JsonOptions> json,
            CancellationToken cancellationToken) =>
            StudioEndpoints.Tagged(
                context,
                new SlotsView(
                    StudioPlan.ContractVersion,
                    [.. (await service.ListAsync(cancellationToken)).Select(s => new SlotView(
                        s.Date, s.BlockKey, s.Show, s.Start.ToUniversalTime(), s.End.ToUniversalTime(),
                        s.FrozenAt.ToUniversalTime(), s.Frozen, s.SlotGone, s.RecordingId, s.Title, s.FromStudio,
                        s.Status, s.State))]),
                json.Value));

        recordings.MapGet("/recordings/{recordingId:guid}", async (
            Guid recordingId, HttpContext context, StudioRecordings service, IOptions<JsonOptions> json,
            CancellationToken cancellationToken) =>
            await service.GetAsync(Caller(context), recordingId, cancellationToken) is { } found
                ? StudioEndpoints.Tagged(context, View(found.Detail, found.Sizes), json.Value)
                : ToProblem(RecordingErrors.NotFound));

        recordings.MapPut("/recordings/{recordingId:guid}", async (
            Guid recordingId, RecordingRequest request, HttpContext context, StudioRecordings service,
            AuditActor actor, CancellationToken cancellationToken) =>
        {
            if (recordingId == Guid.Empty || Read(request) is not { } declaration)
            {
                return ToProblem(RecordingErrors.Invalid);
            }

            if (declaration.Check() is { } refused)
            {
                return AudioEndpoints.ToProblem(refused);
            }

            var caller = Sign(context, actor);
            var (error, takenBy) = await service.DeclareAsync(
                caller, recordingId, declaration, request.Replaces, cancellationToken);
            return error == RecordingErrors.Exists
                ? Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    extensions: new Dictionary<string, object?>
                    {
                        [ApiErrors.CodeKey] = ApiErrors.SlotTaken,
                        ["recordingId"] = takenBy,
                    })
                : Done(error);
        });

        recordings.MapDelete("/recordings/{recordingId:guid}", async (
            Guid recordingId, HttpContext context, StudioRecordings service, AuditActor actor,
            CancellationToken cancellationToken) =>
            Done(await service.DeleteAsync(Sign(context, actor), recordingId, cancellationToken)));

        MapUpload(recordings);
    }

    private static void MapUpload(RouteGroupBuilder recordings)
    {
        const string Path = "/recordings/{recordingId:guid}/parts/{partId:guid}/upload";

        recordings.MapPost(Path, async (
            Guid recordingId, Guid partId, HttpContext context, StudioRecordings service,
            CancellationToken cancellationToken) =>
        {
            var (error, refused, opened) = await service.StartAsync(
                Caller(context), recordingId, partId, cancellationToken);
            return error is not null ? ToProblem(error)
                : refused is { } reason ? AudioEndpoints.ToProblem(reason)
                : Results.Ok(new UploadView(opened!.Size, opened.Received, AudioRules.ChunkBytes));
        });

        // Le morceau est le corps de la requête, son empreinte dans un en-tête, comme un dépôt (ADR-30).
        recordings.MapPut(Path, async (
            Guid recordingId, Guid partId, long offset, HttpContext context, StudioRecordings service,
            AudioUploads uploads, CancellationToken cancellationToken) =>
        {
            if (await service.FindUploadAsync(Caller(context), recordingId, partId, cancellationToken) is not { } open)
            {
                return ToProblem(RecordingErrors.NotFound);
            }

            if (await RequestBody.ReadAsync(context.Request, AudioRules.ChunkBytes, cancellationToken) is not { } chunk)
            {
                return AudioEndpoints.ToProblem(UploadError.TooLarge);
            }

            var (error, _) = await uploads.WriteAsync(
                open, offset, chunk, context.Request.Headers[AudioEndpoints.ChunkHashHeader].ToString(),
                cancellationToken);
            return error is { } reason
                ? AudioEndpoints.ToProblem(reason)
                : Results.Ok(new UploadView(open.SizeBytes, open.ReceivedBytes, AudioRules.ChunkBytes));
        });

        recordings.MapPost($"{Path}/complete", async (
            Guid recordingId, Guid partId, HttpContext context, StudioRecordings service, AuditActor actor,
            CancellationToken cancellationToken) =>
        {
            var (error, refused, mismatch) = await service.CompleteAsync(
                Sign(context, actor), recordingId, partId, cancellationToken);
            return mismatch ? ApiErrors.Problem(StatusCodes.Status409Conflict, ApiErrors.UploadMismatch)
                : refused is { } reason ? AudioEndpoints.ToProblem(reason)
                : Done(error);
        });
    }

    /// <summary>Textes nettoyés et coupés. Nul : une valeur obligatoire manque.</summary>
    private static RecordingDeclaration? Read(RecordingRequest request) =>
        request.Parts.Any(p => p is null || p.Tracks.Any(t => t is null))
            ? null
            : new(request.Date, request.BlockKey, Text(request.Title), [.. request.Parts.Select(p => new DeclaredPart(
                p.PartId, p.Position, p.FileName, p.Size, p.Sha256.ToLowerInvariant(), p.DurationMs, p.AdBreakAfter,
                [.. p.Tracks.Select(t => new DeclaredTrackInput(
                    t.OffsetMs, Text(t.Title) ?? string.Empty, Text(t.Artist), t.DurationMs,
                    StudioEndpoints.Text(t.Isrc, Play.MaxIsrcLength)))]))]);

    private static string? Text(string? value) => StudioEndpoints.Text(
        value is null ? null : new string([.. value.Where(c => !char.IsControl(c))]), RecordingRules.MaxTitleLength);

    private static RecordingView View(RecordingDetail d, IReadOnlyDictionary<Guid, long> sizes) => new(
        StudioPlan.ContractVersion, d.Id, d.Title, d.Start.ToUniversalTime(), d.End.ToUniversalTime(), d.Status,
        d.State, d.Problems, d.FrozenAt.ToUniversalTime(), d.Frozen,
        [.. d.Parts.Select(p =>
        {
            var size = sizes.TryGetValue(p.Id, out var declared)
                ? declared : p.SizeBytes ?? p.Versions.FirstOrDefault()?.SizeBytes ?? 0;
            return new PartView(
                p.Id, p.Position,
                RecordingRules.Status([p.Status]), size, p.ReceivedBytes ?? (p.Status is null ? 0 : size), p.DurationMs,
                p.Rejection is { } rejection ? [rejection] : p.Warnings, p.ExpectedAt?.ToUniversalTime(), p.WontAir,
                p.AirStatus, p.PlayedMs);
        })],
        [.. d.Screens.Select(s => new ScreenView(
            s.PlanItemId, s.Kind, s.At.ToUniversalTime(), s.DurationMs, s.After, s.ExpectedAt?.ToUniversalTime(),
            s.Unplaced, s.AirStatus))]);

    private static StudioCaller Caller(HttpContext context)
    {
        var device = context.Features.GetRequiredFeature<DeviceFeature>();
        return new(device.Id, device.StationId);
    }

    /// <summary>L'action sera au journal au nom de l'appareil.</summary>
    private static StudioCaller Sign(HttpContext context, AuditActor actor)
    {
        var device = context.Features.GetRequiredFeature<DeviceFeature>();
        actor.Set(device.Id, device.Name);
        return new(device.Id, device.StationId);
    }

    private static IResult Done(string? error) => error is null ? Results.NoContent() : ToProblem(error);

    /// <summary>Codes du contrat : ceux, communs, du studio plutôt que ceux du portail.</summary>
    private static IResult ToProblem(string error) => error switch
    {
        RecordingErrors.NotFound => ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound),
        RecordingErrors.Invalid => ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest),
        _ => ApiErrors.Problem(StatusCodes.Status409Conflict, error),
    };
}
