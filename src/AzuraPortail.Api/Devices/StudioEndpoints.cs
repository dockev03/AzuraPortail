using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Devices;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Plays;
using AzuraPortail.Core.Supervision;
using AzuraPortail.Infrastructure.Devices;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace AzuraPortail.Api.Devices;

/// <summary>Contrat studio-v1 : voir docs/api/studio-v1.openapi.json.</summary>
public static class StudioEndpoints
{
    /// <summary>Compteur à part : des essais d'association ne bloquent pas les connexions.</summary>
    public const string PairThrottle = "studio-pair";

    private const int MaxCodeLength = 32;

    private const int MaxSourceLength = 32;

    private const double MinLufs = -100;

    private const double MaxLufs = 20;

    /// <summary>Bien au-delà des éléments que 48 h de plan peuvent garder en cours.</summary>
    private const int MaxKeptItems = 100;

    public sealed record PairRequest(string Code, string? Version = null);

    public sealed record PairResponse(string Token, Guid DeviceId, string Name, DeviceKind Kind);

    public sealed record HelloResponse(string Version, DateTimeOffset ServerTime, string StationName);

    public sealed record NowPlaying(string Title, string Artist, DateTimeOffset StartedAt);

    public sealed record StateRequest(
        bool Live, bool MicOpen, long PlanRevision, int MissingMedia, int PendingPlays, NowPlaying? NowPlaying = null,
        IReadOnlyList<Guid>? KeptItems = null);

    /// <param name="Lufs">Nul : pas assez de son pour mesurer.</param>
    public sealed record EncoderStateRequest(
        bool Streaming, bool Silence, bool Clipping, double? Lufs, bool Recording, bool Standby, string Version);

    public sealed record PlayRequest(
        DateTimeOffset StartedAt,
        DateTimeOffset EndedAt,
        string Source,
        Guid? PlanItemId = null,
        Guid? MediaId = null,
        int? MediaPosition = null,
        string? Title = null,
        string? Artist = null,
        string? Isrc = null);

    public sealed record InboxMessage(
        Guid Id,
        string Type,
        string Change,
        Guid PlanItemId,
        string Label,
        DateTimeOffset DueAt,
        DateTimeOffset WindowEnd,
        DateTimeOffset CreatedAt,
        long Revision,
        DateTimeOffset? SeenAt);

    public sealed record InboxView(int Version, IReadOnlyList<InboxMessage> Messages);

    public sealed record EventRequest(string Type, DateTimeOffset At, string? Label = null);

    private static readonly string _version =
        typeof(StudioEndpoints).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion.Split('+')[0];

    public static void MapStudio(this IEndpointRouteBuilder routes)
    {
        var studio = routes.MapGroup("/api/studio/v1");

        studio.MapPost("/pair", async (
            PairRequest request,
            HttpContext context,
            [FromKeyedServices(PairThrottle)] LoginThrottle throttle,
            DeviceRegistry devices,
            CancellationToken cancellationToken) =>
        {
            if (!throttle.TryEnterAddress(context.Connection.RemoteIpAddress))
            {
                return SessionEndpoints.TooManyAttempts(context);
            }

            if (request.Code.Length > MaxCodeLength || request.Version?.Length > DeviceRegistry.MaxVersionLength)
            {
                return ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest);
            }

            return await devices.PairAsync(request.Code, request.Version, cancellationToken) is { } paired
                ? Results.Ok(new PairResponse(
                    paired.Token, paired.Device.Id, paired.Device.Name, paired.Device.Kind))
                : ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.PairingInvalid);
        }).AllowAnonymous().WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(RequestBody.AnonymousMaxBytes));

        studio.MapGet("/hello", async (
            PortalDbContext db,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
            new HelloResponse(
                _version,
                timeProvider.GetUtcNow(),
                await db.Stations.Select(s => s.Name).SingleAsync(cancellationToken)))
            .RequireDevice();

        studio.MapGet("/plan", async (
            HttpContext context,
            StudioPlan plan,
            IOptions<JsonOptions> json,
            CancellationToken cancellationToken,
            int hours = 48) =>
        {
            if (hours < 1 || hours > StudioPlan.MaxHours)
            {
                return ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest);
            }

            return Tagged(
                context, await plan.ReadAsync(Device(context).StationId, hours, cancellationToken), json.Value);
        }).RequireDevice(DeviceKind.AntennaLive);

        studio.MapGet("/rundowns/{date}", async (
            DateOnly date,
            HttpContext context,
            StudioRundowns rundowns,
            IOptions<JsonOptions> json,
            CancellationToken cancellationToken) =>
            Tagged(
                context, await rundowns.ReadAsync(Device(context).StationId, date, cancellationToken), json.Value))
            .RequireDevice(DeviceKind.AntennaLive);

        studio.MapGet("/media/{id:guid}", async (
            Guid id,
            HttpContext context,
            StudioPlan plan,
            CancellationToken cancellationToken) =>
        {
            if (await plan.FindFileAsync(Device(context).StationId, id, cancellationToken) is not { } file)
            {
                return ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound);
            }

            context.Response.Headers.CacheControl = "private, no-cache";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(
                file.Path, file.ContentType, entityTag: Tag(file.Sha256), enableRangeProcessing: true);
        }).RequireDevice(DeviceKind.AntennaLive);

        studio.MapPut("/state", async (
            StateRequest request,
            HttpContext context,
            StudioJournal journal,
            CancellationToken cancellationToken) =>
        {
            if (request.PendingPlays < 0 || request.MissingMedia < 0 || request.PlanRevision < 0
                || request.KeptItems?.Count > MaxKeptItems)
            {
                return ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest);
            }

            await journal.ReportAsync(
                Device(context).StationId, request.Live, request.PendingPlays, request.PlanRevision,
                request.MissingMedia, request.KeptItems ?? [],
                new StudioDesk(
                    request.MicOpen, Text(request.NowPlaying?.Title), Text(request.NowPlaying?.Artist)),
                cancellationToken);
            return Results.NoContent();
        }).RequireDevice(DeviceKind.AntennaLive);

        studio.MapPut("/encoder/state", async (
            EncoderStateRequest request,
            HttpContext context,
            PortalDbContext db,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            if (request.Lufs is < MinLufs or > MaxLufs || request.Version.Length > DeviceRegistry.MaxVersionLength
                || request.Version.Contains('\0'))
            {
                return ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest);
            }

            var device = Device(context);
            var state = await db.EncoderStates.SingleOrDefaultAsync(s => s.DeviceId == device.Id, cancellationToken);
            if (state is null)
            {
                state = new EncoderState { StationId = device.StationId, DeviceId = device.Id };
                db.EncoderStates.Add(state);
            }

            state.Streaming = request.Streaming;
            state.Silence = request.Silence;
            state.Clipping = request.Clipping;
            state.Lufs = request.Lufs;
            state.Recording = request.Recording;
            state.Standby = request.Standby;
            state.Version = request.Version;
            state.ReceivedAt = timeProvider.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);
            return Results.NoContent();
        }).RequireDevice(DeviceKind.Encoder);

        studio.MapPut("/plays/{eventId:guid}", async (
            Guid eventId,
            PlayRequest request,
            HttpContext context,
            StudioJournal journal,
            CancellationToken cancellationToken) =>
        {
            if (!IsValid(request))
            {
                return ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest);
            }

            var device = Device(context);
            var play = new StudioPlay(
                request.StartedAt, request.EndedAt, request.PlanItemId, request.MediaId, request.MediaPosition,
                Text(request.Title), Text(request.Artist), Text(request.Isrc), request.Source);
            return Outcome(
                await journal.StoreAsync(device.StationId, device.Name, eventId, play, cancellationToken));
        }).RequireDevice(DeviceKind.AntennaLive);

        MapInbox(studio);
        studio.MapStudioArchive();
        studio.MapStudioRecordings();
    }

    private static void MapInbox(RouteGroupBuilder studio)
    {
        studio.MapGet("/inbox", async (
            HttpContext context,
            StudioAlerts alerts,
            IOptions<JsonOptions> json,
            CancellationToken cancellationToken) =>
        {
            var open = await alerts.OpenAsync(Device(context).StationId, cancellationToken);
            return Tagged(
                context,
                new InboxView(StudioPlan.ContractVersion, [.. open.Select(a => new InboxMessage(
                    a.Id, "plan_change", a.Change, a.PlayoutItemId, a.Label, a.DueAt, a.WindowEnd, a.CreatedAt,
                    a.Revision, a.SeenAt))]),
                json.Value);
        }).RequireDevice(DeviceKind.AntennaLive);

        studio.MapPost("/inbox/{id:guid}/seen", async (
            Guid id, HttpContext context, StudioAlerts alerts, CancellationToken cancellationToken) =>
            await alerts.MarkSeenAsync(Device(context).StationId, id, cancellationToken)
                ? Results.NoContent()
                : ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound))
            .RequireDevice(DeviceKind.AntennaLive);

        studio.MapPut("/events/{eventId:guid}", async (
            Guid eventId,
            EventRequest request,
            HttpContext context,
            StudioJournal journal,
            CancellationToken cancellationToken) =>
        {
            if (request.Type != AirEventType.Marker || request.At == default)
            {
                return ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest);
            }

            var device = Device(context);
            var result = await journal.StoreEventAsync(
                device.StationId, device.Name, eventId, request.Type, request.At,
                Text(request.Label, AirEvent.MaxLabelLength), cancellationToken);
            return Outcome(result);
        }).RequireDevice(DeviceKind.AntennaLive);
    }

    private static IResult Outcome(StudioPlayResult result) => result switch
    {
        StudioPlayResult.Conflict => ApiErrors.Problem(StatusCodes.Status409Conflict, ApiErrors.EventConflict),
        StudioPlayResult.ClockSkew =>
            ApiErrors.Problem(StatusCodes.Status422UnprocessableEntity, ApiErrors.ClockSkew),
        _ => Results.NoContent(),
    };

    /// <summary>Un élément du plan avec son et place, ou un titre musical. L'un ou l'autre, jamais un mélange.</summary>
    private static bool IsValid(PlayRequest play) =>
        play.EndedAt >= play.StartedAt
        && play.Source.Length is > 0 and <= MaxSourceLength
        && !(play.Isrc?.Trim().Length > Play.MaxIsrcLength)
        && (play.PlanItemId is null
            ? play is { MediaId: null, MediaPosition: null, Artist: not null } && Text(play.Title) is not null
            : play is { MediaId: not null, MediaPosition: >= 0 });

    /// <summary>
    /// Trop long : coupé plutôt que refusé, un passage réel ne doit pas être perdu pour un titre. PostgreSQL
    /// n'accepte pas le caractère nul.
    /// </summary>
    internal static string? Text(string? value, int maxLength = Play.MaxTextLength)
    {
        var text = value?.Replace("\0", "", StringComparison.Ordinal).Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        // Un émoji occupe deux caractères : ne pas en garder la moitié.
        var length = Math.Min(text.Length, maxLength);
        return text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];
    }

    /// <summary>Réponse relue souvent : l'empreinte du contenu sert d'<c>ETag</c>, 304 si rien n'a changé.</summary>
    internal static IResult Tagged<T>(HttpContext context, T value, JsonOptions json)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(value, json.SerializerOptions);
        context.Response.Headers.CacheControl = "private, no-cache";
        return Results.Bytes(
            body, "application/json", entityTag: Tag(Convert.ToHexStringLower(SHA256.HashData(body))));
    }

    private static DeviceFeature Device(HttpContext context) => context.Features.Get<DeviceFeature>()!;

    private static EntityTagHeaderValue Tag(string value) => new($"\"{value}\"");
}
