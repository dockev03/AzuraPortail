using System.Buffers.Text;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Audit;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace AzuraPortail.Api.Accounts;

/// <summary>Lit le cookie de session. Compte et droits viennent de la base à chaque requête.</summary>
public sealed class SessionAuthentication(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    SessionService sessions,
    AuditActor actor)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Session";

    // Préfixe __Host- : le navigateur exige Secure, Path=/ et aucun domaine.
    public const string CookieName = "__Host-portal_session";

    public const string DeviceCookieName = "__Host-portal_device";

    public const string TrustedDeviceCookieName = "__Host-portal_trusted";

    public const string CsrfHeader = "X-CSRF-Token";

    public static CookieOptions Cookie(DateTimeOffset? expires = null) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Lax,
        Path = "/",
        Expires = expires,
    };

    /// <summary>Lié à la session : illisible depuis un autre site, inutile sans le cookie.</summary>
    public static string CsrfToken(string sessionToken) => Base64Url.EncodeToString(
        HMACSHA256.HashData(Encoding.UTF8.GetBytes(sessionToken), "csrf"u8));

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        // Une route ouverte ignore la session : le site et /health répondent même sans base.
        if (Context.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() is not null
            || !Request.Cookies.TryGetValue(CookieName, out var token) || string.IsNullOrEmpty(token))
        {
            return AuthenticateResult.NoResult();
        }

        var user = await sessions.FindAsync(token, Context.RequestAborted);
        if (user is null)
        {
            return AuthenticateResult.Fail("Session inconnue, expirée ou révoquée.");
        }

        actor.Set(user.UserId, user.Name);
        Context.Features.Set(user);
        Context.Features.Set(new CsrfFeature(CsrfToken(token)));
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, user.UserId.ToString())], SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties) =>
        ApiErrors.Problem(StatusCodes.Status401Unauthorized, ApiErrors.Unauthenticated).ExecuteAsync(Context);

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties) =>
        ApiErrors.Problem(
            StatusCodes.Status403Forbidden,
            Context.Features.Get<SignedInUser>() switch
            {
                { Otp.Pending: true } => ApiErrors.OtpRequired,
                { Rights.OtpSetupRequired: true } => ApiErrors.OtpSetupRequired,
                _ => Context.Features.Get<AccessRefusal>()?.Code ?? ApiErrors.Forbidden,
            }).ExecuteAsync(Context);
}

public sealed record CsrfFeature(string Token);

public static class CsrfProtection
{
    /// <summary>
    /// Toute écriture faite avec une session exige l'en-tête anti-CSRF. Les routes ouvertes
    /// ignorent la session et n'acceptent que du JSON, qu'un autre site ne peut pas
    /// envoyer sans accord CORS.
    /// </summary>
    public static IApplicationBuilder UseCsrfProtection(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            var expected = context.Features.Get<CsrfFeature>();
            var isRead = HttpMethods.IsGet(context.Request.Method)
                || HttpMethods.IsHead(context.Request.Method)
                || HttpMethods.IsOptions(context.Request.Method);
            if (expected is null || isRead || Matches(context, expected.Token))
            {
                await next(context);
                return;
            }

            await ApiErrors.Problem(StatusCodes.Status403Forbidden, ApiErrors.CsrfFailed).ExecuteAsync(context);
        });

    private static bool Matches(HttpContext context, string expected) =>
        CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(context.Request.Headers[SessionAuthentication.CsrfHeader].ToString()),
            Encoding.UTF8.GetBytes(expected));
}
