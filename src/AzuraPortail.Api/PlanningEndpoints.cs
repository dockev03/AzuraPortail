using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Planning;
using AzuraPortail.Infrastructure;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Planning;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;

namespace AzuraPortail.Api;

/// <summary>Planning (GRI-05) et réservation du studio (GRI-06).</summary>
public static class PlanningEndpoints
{
    public const string FeedThrottle = "calendar";

    public sealed record AvailabilityRequest(DayOfWeek[] Days, TimeOnly From, TimeOnly To);

    /// <summary><paramref name="UserId"/> nul : pour soi.</summary>
    public sealed record AbsenceRequest(DateOnly From, DateOnly To, Guid? UserId = null);

    public sealed record ReplacementRequest(
        Guid ShowId, DateOnly Date, Guid SlotKey, Guid SubstituteId, Guid? AbsentId = null);

    public sealed record AnswerRequest(bool Accept);

    public sealed record DecisionRequest(bool Approve);

    public sealed record BookingRequest(DateOnly Date, TimeOnly From, TimeOnly To, string Reason);

    public sealed record StudioView(bool CanBook, IReadOnlyList<BookingView> Bookings);

    public sealed record FeedView(DateTimeOffset? IssuedAt);

    /// <summary>Adresse complète, montrée une seule fois.</summary>
    public sealed record IssuedFeed(string Url);

    public static void MapPlanning(this IEndpointRouteBuilder routes)
    {
        MapShifts(routes.MapGroup("/api/planning").RequireAuthorizationFor(PortalAction.Planning));
        MapStudioBookings(routes.MapGroup("/api/studio-bookings"));
        MapFeed(routes);
    }

    private static void MapShifts(RouteGroupBuilder planning)
    {
        planning.MapGet("/", async (
            HttpContext context, PlanningService service, CancellationToken cancellationToken) =>
            await service.ViewAsync(Actor(context), cancellationToken));

        planning.MapPost("/availabilities", async (
            AvailabilityRequest request, HttpContext context, PlanningService service,
            CancellationToken cancellationToken) =>
            Answer(await service.AddAvailabilityAsync(
                User(context).UserId, request.Days, request.From, request.To, cancellationToken)));

        planning.MapDelete("/availabilities/{id:guid}", async (
            Guid id, HttpContext context, PlanningService service, CancellationToken cancellationToken) =>
            Answer(await service.RemoveAvailabilityAsync(User(context).UserId, id, cancellationToken)));

        planning.MapPost("/absences", async (
            AbsenceRequest request, HttpContext context, PlanningService service,
            CancellationToken cancellationToken) =>
            Answer(await service.AddAbsenceAsync(
                Actor(context), request.UserId ?? User(context).UserId, request.From, request.To, cancellationToken)));

        planning.MapDelete("/absences/{id:guid}", async (
            Guid id, HttpContext context, PlanningService service, CancellationToken cancellationToken) =>
            Answer(await service.RemoveAbsenceAsync(Actor(context), id, cancellationToken)));

        planning.MapGet("/candidates", async (
            Guid showId, DateOnly date, Guid slotKey, Guid? absentId, HttpContext context, PlanningService service,
            CancellationToken cancellationToken) =>
        {
            var (error, people) = await service.CandidatesAsync(
                Actor(context), new(showId, date, slotKey), absentId ?? User(context).UserId, cancellationToken);
            return error is null ? Results.Ok(people) : Answer(error);
        });

        planning.MapPost("/replacements", async (
            ReplacementRequest request, HttpContext context, PlanningService service,
            CancellationToken cancellationToken) =>
            Answer(await service.ProposeAsync(
                Actor(context), new(request.ShowId, request.Date, request.SlotKey),
                request.AbsentId ?? User(context).UserId, request.SubstituteId, cancellationToken)));

        planning.MapPost("/replacements/{id:guid}/answer", async (
            Guid id, AnswerRequest request, HttpContext context, PlanningService service,
            CancellationToken cancellationToken) =>
            Answer(await service.AnswerAsync(Actor(context), id, request.Accept, cancellationToken)));

        planning.MapPost("/replacements/{id:guid}/decision", async (
            Guid id, DecisionRequest request, HttpContext context, PlanningService service,
            CancellationToken cancellationToken) =>
            Answer(await service.DecideAsync(Actor(context), id, request.Approve, cancellationToken)));

        planning.MapDelete("/replacements/{id:guid}", async (
            Guid id, HttpContext context, PlanningService service, CancellationToken cancellationToken) =>
            Answer(await service.CancelAsync(Actor(context), id, cancellationToken)));
    }

    private static void MapStudioBookings(RouteGroupBuilder studio)
    {
        studio.RequireActiveAccount();

        studio.MapGet("/", async (
            HttpContext context, BookingService service, CancellationToken cancellationToken) =>
            new StudioView(
                User(context).Rights.AllowsSomewhere(PortalAction.BookStudio),
                await service.UpcomingAsync(User(context).UserId, ManagesBookings(context), cancellationToken)));

        studio.MapPost("/", async (
            BookingRequest request, HttpContext context, BookingService service,
            CancellationToken cancellationToken) =>
            Answer(await service.BookAsync(
                User(context).UserId, request.Date, request.From, request.To, request.Reason, cancellationToken)))
            .RequireAuthorizationFor(PortalAction.BookStudio);

        studio.MapDelete("/{id:guid}", async (
            Guid id, HttpContext context, BookingService service, CancellationToken cancellationToken) =>
            Answer(await service.CancelAsync(
                User(context).UserId, ManagesBookings(context), id, cancellationToken)));
    }

    private static void MapFeed(IEndpointRouteBuilder routes)
    {
        var mine = routes.MapGroup("/api/calendar-feed").RequireActiveAccount();

        mine.MapGet("/", async (
            HttpContext context, CalendarFeeds feeds, CancellationToken cancellationToken) =>
            new FeedView(await feeds.IssuedAtAsync(User(context).UserId, cancellationToken)));

        mine.MapPost("/", async (
            HttpContext context, CalendarFeeds feeds, IOptions<PortalOptions> options,
            CancellationToken cancellationToken) =>
            new IssuedFeed(options.Value.Link(
                $"/api/calendar/{await feeds.IssueAsync(User(context).UserId, cancellationToken)}.ics")));

        mine.MapDelete("/", async (
            HttpContext context, CalendarFeeds feeds, CancellationToken cancellationToken) =>
        {
            await feeds.RevokeAsync(User(context).UserId, cancellationToken);
            return Results.NoContent();
        });

        // Une application d'agenda n'a ni session ni en-tête : l'adresse secrète est la seule preuve.
        routes.MapGet("/api/calendar/{token}.ics", async (
            string token, HttpContext context, CalendarFeeds feeds,
            [FromKeyedServices(FeedThrottle)] LoginThrottle throttle,
            CancellationToken cancellationToken) =>
        {
            if (!throttle.TryEnterAddress(context.Connection.RemoteIpAddress)
                || !throttle.TryEnterAccount(Convert.ToHexString(SecretToken.Hash(token))))
            {
                return ApiErrors.Problem(StatusCodes.Status429TooManyRequests, ApiErrors.TooManyAttempts);
            }

            if (await feeds.ReadAsync(token, cancellationToken) is not { } calendar)
            {
                return ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound);
            }

            context.Response.Headers.CacheControl = "private, no-store";
            return Results.Text(calendar, "text/calendar; charset=utf-8");
        }).AllowAnonymous();
    }

    private static SignedInUser User(HttpContext context) => context.Features.GetRequiredFeature<SignedInUser>();

    private static PlanningActor Actor(HttpContext context)
    {
        var user = User(context);
        return new(user.UserId, user.Rights.Allows(PortalAction.ManagePlanning, AccessLevel.Write), user.Rights.IsAdmin);
    }

    private static bool ManagesBookings(HttpContext context) =>
        User(context).Rights.Allows(PortalAction.ManageBookings, AccessLevel.Write);

    private static IResult Answer(string? error) => error is null
        ? Results.NoContent()
        : ApiErrors.Problem(
            error switch
            {
                PlanningErrors.NotFound => StatusCodes.Status404NotFound,
                PlanningErrors.Forbidden => StatusCodes.Status403Forbidden,
                PlanningErrors.Invalid or PlanningErrors.BookingInvalid => StatusCodes.Status400BadRequest,
                _ => StatusCodes.Status409Conflict,
            },
            error);
}
