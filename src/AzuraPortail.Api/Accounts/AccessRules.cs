using AzuraPortail.Core.Access;
using AzuraPortail.Infrastructure.Accounts;
using Microsoft.AspNetCore.Authorization;

namespace AzuraPortail.Api.Accounts;

/// <summary>Règle d'accès d'une route. Chaque route en déclare une ; sans règle, tout est refusé.</summary>
public sealed class AccessRequirement(Func<SignedInUser, bool> isAllowed, string refusal = ApiErrors.Forbidden)
    : IAuthorizationRequirement
{
    /// <summary>Code d'erreur renvoyé si cette règle est la seule refusée.</summary>
    public string Refusal => refusal;

    public bool IsAllowed(SignedInUser user) => isAllowed(user);
}

/// <summary>Motif du refus. « Interdit » l'emporte : saisir un code ne donnerait pas le droit.</summary>
public sealed record AccessRefusal(string Code);

public sealed class AccessRequirementHandler(IHttpContextAccessor accessor)
    : AuthorizationHandler<AccessRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        AccessRequirement requirement)
    {
        var features = accessor.HttpContext?.Features;
        var user = features?.Get<SignedInUser>();
        if (user is not null && requirement.IsAllowed(user))
        {
            context.Succeed(requirement);
        }
        else if (features?.Get<AccessRefusal>()?.Code != ApiErrors.Forbidden)
        {
            features?.Set(new AccessRefusal(requirement.Refusal));
        }

        return Task.CompletedTask;
    }
}

public static class AccessRules
{
    /// <summary>Session ouverte, même si le code OTP est encore attendu. Réservé à sa propre session.</summary>
    public static TBuilder RequireSession<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.Require(_ => true);

    /// <summary>Second facteur franchi s'il existe, même si l'OTP reste à activer. Réservé à son propre OTP.</summary>
    public static TBuilder RequireVerifiedSession<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.Require(user => !user.Otp.Pending);

    /// <summary>
    /// Action sensible : un code saisi depuis peu, en plus de la règle d'accès. Un appareil de confiance
    /// n'en dispense pas. Sans objet pour une personne sans OTP.
    /// </summary>
    public static TBuilder RequireRecentCode<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.Require(user => !user.Otp.Active || user.Otp.HasRecentCode, ApiErrors.OtpCodeRequired);

    /// <summary>Compte utilisable. La route filtre elle-même selon l'émission.</summary>
    public static TBuilder RequireActiveAccount<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.Require(user => !user.Otp.Pending && !user.Rights.OtpSetupRequired);

    /// <summary>Droit valable pour toute la station.</summary>
    public static TBuilder RequireAccess<TBuilder>(this TBuilder builder, PortalAction action, AccessLevel level)
        where TBuilder : IEndpointConventionBuilder =>
        builder.Require(user => user.Rights.Allows(action, level));

    /// <summary>Droit sur ce qui est à soi, quelle que soit la portée du rôle.</summary>
    public static TBuilder RequireAuthorizationFor<TBuilder>(this TBuilder builder, PortalAction action)
        where TBuilder : IEndpointConventionBuilder =>
        builder.Require(user => !user.Otp.Pending && user.Rights.AllowsSomewhere(action));

    /// <summary>
    /// Lecture de ce qui n'appartient à aucune émission (bibliothèque) : ouverte quelle que soit la portée du
    /// rôle. Modifier demande toujours le droit sur toute la station.
    /// </summary>
    public static TBuilder RequireReadSomewhere<TBuilder>(this TBuilder builder, PortalAction action)
        where TBuilder : IEndpointConventionBuilder =>
        builder.Require(user => !user.Otp.Pending && user.Rights.AllowsSomewhere(action, AccessLevel.Read));

    private static TBuilder Require<TBuilder>(
        this TBuilder builder,
        Func<SignedInUser, bool> isAllowed,
        string refusal = ApiErrors.Forbidden)
        where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(policy => policy.AddRequirements(new AccessRequirement(isAllowed, refusal)));
}
