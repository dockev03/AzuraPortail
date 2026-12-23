using System.Globalization;
using AzuraPortail.Core.Access;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Api.Accounts;

/// <summary>Double authentification de la personne connectée. Celle des autres : /api/users.</summary>
public static class OtpEndpoints
{
    private const int MaxCodeLength = 64;

    public sealed record CodeRequest(string Code, bool TrustDevice = false);

    public sealed record ConfirmRequest(string Code);

    public sealed record RecoveryCodesView(IReadOnlyList<string> RecoveryCodes);

    public sealed record TrustedDeviceView(Guid Id, string Name, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt);

    public sealed record OtpView(
        bool IsActive,
        bool IsMandatory,
        int RecoveryCodesLeft,
        IReadOnlyList<TrustedDeviceView> TrustedDevices);

    public static void MapOtp(this IEndpointRouteBuilder routes)
    {
        // Seule action, avec la déconnexion, permise tant que le code est attendu.
        routes.MapPost("/api/session/otp", VerifyAsync).RequireSession();

        var mine = routes.MapGroup("/api/account/otp").RequireVerifiedSession();

        mine.MapGet("", async (
            HttpContext context,
            PortalDbContext db,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var user = User(context);
            var now = timeProvider.GetUtcNow();
            return new OtpView(
                user.Otp.Active,
                user.Grants.Any(grant => AccessMatrix.RequiresOtp(grant.Role)),
                await db.RecoveryCodes.CountAsync(c => c.UserId == user.UserId, cancellationToken),
                await db.TrustedDevices.AsNoTracking()
                    .Where(d => d.UserId == user.UserId && d.ExpiresAt > now)
                    .OrderByDescending(d => d.CreatedAt)
                    .Select(d => new TrustedDeviceView(d.Id, d.Name, d.CreatedAt, d.ExpiresAt))
                    .ToListAsync(cancellationToken));
        });

        mine.MapPost("/setup", async (HttpContext context, OtpService otp, CancellationToken cancellationToken) =>
            await otp.StartAsync(User(context).UserId, cancellationToken)).RequireRecentCode();

        mine.MapPost("/confirm", async (
            ConfirmRequest request,
            HttpContext context,
            OtpService otp,
            CancellationToken cancellationToken) =>
        {
            var user = User(context);
            return request.Code.Length <= MaxCodeLength
                && await otp.ConfirmAsync(user.UserId, user.SessionId, request.Code, cancellationToken) is { } codes
                    ? Results.Ok(new RecoveryCodesView(codes))
                    : ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.OtpInvalid);
        }).RequireRecentCode();

        mine.MapPost("/recovery-codes", async (
            HttpContext context,
            OtpService otp,
            CancellationToken cancellationToken) =>
            await otp.RenewRecoveryCodesAsync(User(context).UserId, cancellationToken) is { } codes
                ? Results.Ok(new RecoveryCodesView(codes))
                : ToProblem(context, new OtpCheck(OtpError.NotActive))).RequireRecentCode();

        mine.MapDelete("", async (HttpContext context, OtpService otp, CancellationToken cancellationToken) =>
            await otp.DisableAsync(User(context).UserId, cancellationToken) is { } error
                ? ToProblem(context, new OtpCheck(error))
                : Results.NoContent()).RequireRecentCode();

        mine.MapDelete("/trusted-devices/{id:guid}", async (
            Guid id,
            HttpContext context,
            TrustedDeviceService devices,
            CancellationToken cancellationToken) =>
            await devices.RevokeAsync(User(context).UserId, id, cancellationToken)
                ? Results.NoContent()
                : ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound));
    }

    private static async Task<IResult> VerifyAsync(
        CodeRequest request,
        HttpContext context,
        LoginThrottle throttle,
        OtpService otp,
        TrustedDeviceService devices,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!throttle.TryEnterAddress(context.Connection.RemoteIpAddress))
        {
            return SessionEndpoints.TooManyAttempts(context);
        }

        if (request.Code.Length > MaxCodeLength)
        {
            return ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.OtpInvalid);
        }

        var user = User(context);
        var check = await otp.VerifyAsync(user.UserId, user.SessionId, request.Code, cancellationToken);
        if (check.Error is not null)
        {
            return ToProblem(context, check);
        }

        var now = timeProvider.GetUtcNow();
        if (user.Otp.Pending)
        {
            // La session passe à sa durée normale : le cookie doit la suivre.
            context.Response.Cookies.Append(
                SessionAuthentication.CookieName,
                context.Request.Cookies[SessionAuthentication.CookieName]!,
                SessionAuthentication.Cookie(now + SessionService.Lifetime));
        }

        if (request.TrustDevice)
        {
            var token = await devices.TrustAsync(
                user.UserId, context.Request.Headers.UserAgent.ToString(), cancellationToken);
            context.Response.Cookies.Append(
                SessionAuthentication.TrustedDeviceCookieName,
                token,
                SessionAuthentication.Cookie(now + TrustedDeviceService.Lifetime));
        }

        return Results.NoContent();
    }

    private static IResult ToProblem(HttpContext context, OtpCheck check)
    {
        if (check.Error == OtpError.Blocked)
        {
            context.Response.Headers.RetryAfter =
                Math.Ceiling(check.RetryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        }

        return check.Error switch
        {
            OtpError.Invalid => ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.OtpInvalid),
            OtpError.Blocked => ApiErrors.Problem(StatusCodes.Status429TooManyRequests, ApiErrors.OtpBlocked),
            OtpError.NotActive => ApiErrors.Problem(StatusCodes.Status409Conflict, ApiErrors.OtpNotActive),
            OtpError.Mandatory => ApiErrors.Problem(StatusCodes.Status409Conflict, ApiErrors.OtpMandatory),
            _ => throw new ArgumentOutOfRangeException(nameof(check), check, null),
        };
    }

    private static SignedInUser User(HttpContext context) => context.Features.GetRequiredFeature<SignedInUser>();
}
