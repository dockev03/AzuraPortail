using System.Security.Claims;
using System.Text.Encodings.Web;
using AzuraPortail.Core.Devices;
using AzuraPortail.Infrastructure.Devices;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace AzuraPortail.Api.Devices;

/// <summary>Jeton d'appareil en en-tête <c>Authorization: Bearer</c>, relu en base à chaque requête.</summary>
public sealed class DeviceAuthentication(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    DeviceRegistry devices)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Device";

    private const string Prefix = "Bearer ";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.NoResult();
        }

        var device = await devices.FindAsync(header[Prefix.Length..].Trim(), Context.RequestAborted);
        if (device is null)
        {
            return AuthenticateResult.Fail("Jeton d'appareil inconnu ou révoqué.");
        }

        Context.Features.Set(new DeviceFeature(device.Id, device.StationId, device.Name, device.Kind));
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, device.Id.ToString())], SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties) =>
        ApiErrors.Problem(StatusCodes.Status401Unauthorized, ApiErrors.Unauthenticated).ExecuteAsync(Context);

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties) =>
        ApiErrors.Problem(StatusCodes.Status403Forbidden, ApiErrors.Forbidden).ExecuteAsync(Context);
}

public sealed record DeviceFeature(Guid Id, Guid StationId, string Name, DeviceKind Kind);

/// <summary>Règle d'accès d'une route du studio. Sans type indiqué, tout appareil associé passe.</summary>
public sealed class DeviceRequirement(params DeviceKind[] kinds) : IAuthorizationRequirement
{
    public bool IsAllowed(DeviceKind kind) => kinds.Length == 0 || kinds.Contains(kind);
}

public sealed class DeviceRequirementHandler(IHttpContextAccessor accessor)
    : AuthorizationHandler<DeviceRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        DeviceRequirement requirement)
    {
        if (accessor.HttpContext?.Features.Get<DeviceFeature>() is { } device && requirement.IsAllowed(device.Kind))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}

public static class DeviceAccessRules
{
    public static TBuilder RequireDevice<TBuilder>(this TBuilder builder, params DeviceKind[] kinds)
        where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(policy => policy
            .AddAuthenticationSchemes(DeviceAuthentication.SchemeName)
            .AddRequirements(new DeviceRequirement(kinds)));
}
