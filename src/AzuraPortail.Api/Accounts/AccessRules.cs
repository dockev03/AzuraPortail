using AzuraPortail.Core.Access;
using AzuraPortail.Infrastructure.Accounts;
using Microsoft.AspNetCore.Authorization;

namespace AzuraPortail.Api.Accounts;

/// <summary>Règle d'accès d'une route. Chaque route en déclare une ; sans règle, tout est refusé.</summary>
public sealed class AccessRequirement(Func<SignedInUser, bool> isAllowed) : IAuthorizationRequirement
{
    public bool IsAllowed(SignedInUser user) => isAllowed(user);
}

public sealed class AccessRequirementHandler(IHttpContextAccessor accessor)
    : AuthorizationHandler<AccessRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        AccessRequirement requirement)
    {
        var user = accessor.HttpContext?.Features.Get<SignedInUser>();
        if (user is not null && requirement.IsAllowed(user))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}

public static class AccessRules
{
    /// <summary>Session ouverte, même si l'OTP reste à activer. Réservé à sa propre session.</summary>
    public static TBuilder RequireSession<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.Require(_ => true);

    /// <summary>Compte utilisable. La route filtre elle-même selon l'émission.</summary>
    public static TBuilder RequireActiveAccount<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.Require(user => !user.Rights.OtpSetupRequired);

    /// <summary>Droit valable pour toute la station.</summary>
    public static TBuilder RequireAccess<TBuilder>(this TBuilder builder, PortalAction action, AccessLevel level)
        where TBuilder : IEndpointConventionBuilder =>
        builder.Require(user => user.Rights.Allows(action, level));

    private static TBuilder Require<TBuilder>(this TBuilder builder, Func<SignedInUser, bool> isAllowed)
        where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(policy => policy.AddRequirements(new AccessRequirement(isAllowed)));
}
