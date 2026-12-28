using AzuraPortail.Core.Accounts;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Notifications;
using Microsoft.AspNetCore.Http.Features;

namespace AzuraPortail.Api.Accounts;

public static class SessionEndpoints
{
    public sealed record LoginRequest(string Email, string Password);

    public sealed record AcceptInvitationRequest(string Token, string Password);

    public sealed record SessionView(
        Guid UserId,
        string Email,
        string Name,
        IReadOnlyList<GrantView> Roles,
        bool OtpSetupRequired,
        bool OtpPending,
        string CsrfToken);

    public static void MapSession(this IEndpointRouteBuilder routes)
    {
        routes.MapPost("/api/session", LoginAsync).AllowAnonymous()
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(RequestBody.AnonymousMaxBytes));
        routes.MapPost("/api/invitations/accept", AcceptAsync).AllowAnonymous()
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(RequestBody.AnonymousMaxBytes));

        routes.MapGet("/api/session", (HttpContext context) =>
        {
            var user = context.Features.GetRequiredFeature<SignedInUser>();
            var csrf = context.Features.GetRequiredFeature<CsrfFeature>();
            return new SessionView(
                user.UserId,
                user.Email,
                user.Name,
                [.. user.Grants.Select(g => new GrantView(g.Role, g.ShowId))],
                user.Rights.OtpSetupRequired,
                user.Otp.Pending,
                csrf.Token);
        }).RequireSession();

        routes.MapDelete("/api/session", async (
            HttpContext context,
            SessionService sessions,
            CancellationToken cancellationToken) =>
        {
            await sessions.CloseAsync(
                context.Features.GetRequiredFeature<SignedInUser>().SessionId, cancellationToken);
            context.Response.Cookies.Delete(SessionAuthentication.CookieName, SessionAuthentication.Cookie());
            return Results.NoContent();
        }).RequireSession();
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request,
        HttpContext context,
        LoginThrottle throttle,
        SessionService sessions,
        DeviceService devices,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (request.Email.Length > AccountEndpoints.MaxEmailLength
            || request.Password.Length > PasswordPolicy.MaxLength)
        {
            return ApiErrors.Problem(StatusCodes.Status401Unauthorized, ApiErrors.InvalidCredentials);
        }

        var email = AppUser.NormalizeEmail(request.Email);
        if (!throttle.TryEnterAddress(context.Connection.RemoteIpAddress) || !throttle.TryEnterAccount(email))
        {
            return TooManyAttempts(context);
        }

        if (await sessions.OpenAsync(
                email,
                request.Password,
                context.Request.Cookies[SessionAuthentication.TrustedDeviceCookieName],
                cancellationToken) is not { } opened)
        {
            return ApiErrors.Problem(StatusCodes.Status401Unauthorized, ApiErrors.InvalidCredentials);
        }

        throttle.Reset(email);
        context.Response.Cookies.Append(
            SessionAuthentication.CookieName, opened.Token, SessionAuthentication.Cookie(opened.ExpiresAt));

        var device = await devices.RecognizeAsync(
            opened.UserId,
            context.Request.Cookies[SessionAuthentication.DeviceCookieName],
            context.Request.Headers.UserAgent.ToString(),
            cancellationToken);
        context.Response.Cookies.Append(
            SessionAuthentication.DeviceCookieName,
            device,
            SessionAuthentication.Cookie(timeProvider.GetUtcNow() + DeviceService.Lifetime));
        return Results.NoContent();
    }

    private static async Task<IResult> AcceptAsync(
        AcceptInvitationRequest request,
        HttpContext context,
        LoginThrottle throttle,
        InvitationService invitations,
        CancellationToken cancellationToken)
    {
        if (!throttle.TryEnterAddress(context.Connection.RemoteIpAddress))
        {
            return TooManyAttempts(context);
        }

        return await invitations.AcceptAsync(request.Token, request.Password, cancellationToken) is { } error
            ? AccountEndpoints.ToProblem(error)
            : Results.NoContent();
    }

    internal static IResult TooManyAttempts(HttpContext context)
    {
        context.Response.Headers.RetryAfter =
            ((int)LoginThrottle.Window.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return ApiErrors.Problem(StatusCodes.Status429TooManyRequests, ApiErrors.TooManyAttempts);
    }
}
