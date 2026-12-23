using System.Net.Mail;
using AzuraPortail.Core.Access;
using AzuraPortail.Infrastructure;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AzuraPortail.Api.Accounts;

public sealed record GrantView(Role Role, Guid? ShowId = null);

public static class AccountEndpoints
{
    public const int MaxEmailLength = 254;

    private const int MaxNameLength = 200;

    private const int MaxGrants = 200;

    public sealed record InviteRequest(string Email, string Name, GrantView[] Roles);

    public sealed record UpdateRequest(string Name, bool IsActive);

    public sealed record RolesRequest(GrantView[] Roles);

    public sealed record UserView(
        Guid Id,
        string Email,
        string Name,
        bool IsActive,
        bool HasPassword,
        bool OtpActive,
        DateTimeOffset? LastLoginAt,
        IReadOnlyList<GrantView> Roles);

    /// <summary>Lien montré une seule fois.</summary>
    public sealed record InvitationView(Guid UserId, string Link, DateTimeOffset ExpiresAt);

    public static void MapAccounts(this IEndpointRouteBuilder routes)
    {
        var all = routes.MapGroup("/api/users").RequireAccess(PortalAction.ManageSettings, AccessLevel.Write);
        var users = all.MapGroup("").RequireRecentCode();

        all.MapGet("", async (PortalDbContext db, CancellationToken cancellationToken) =>
            await db.Users.AsNoTracking()
                .OrderBy(u => u.Name).ThenBy(u => u.Id)
                .Select(u => new UserView(
                    u.Id,
                    u.Email,
                    u.Name,
                    u.IsActive,
                    u.PasswordHash != null,
                    db.UserOtps.Any(o => o.UserId == u.Id && o.Secret != null),
                    u.LastLoginAt,
                    u.Grants.Select(g => new GrantView(g.Role, g.ShowId)).ToList()))
                .ToListAsync(cancellationToken));

        users.MapPost("", async (
            InviteRequest request,
            AccountService accounts,
            IOptions<PortalOptions> options,
            CancellationToken cancellationToken) =>
        {
            if (!IsEmail(request.Email) || !IsName(request.Name) || request.Roles.Length > MaxGrants)
            {
                return Invalid();
            }

            var (error, user, invitation) = await accounts.InviteAsync(
                request.Email, request.Name, ToGrants(request.Roles), cancellationToken);
            return error is null
                ? Results.Json(ToView(user!.Id, invitation!, options.Value), statusCode: StatusCodes.Status201Created)
                : ToProblem(error.Value);
        });

        users.MapPut("/{id:guid}", async (
            Guid id,
            UpdateRequest request,
            AccountService accounts,
            CancellationToken cancellationToken) =>
            IsName(request.Name)
                ? ToResult(await accounts.UpdateAsync(id, request.Name, request.IsActive, cancellationToken))
                : Invalid());

        users.MapPut("/{id:guid}/roles", async (
            Guid id,
            RolesRequest request,
            AccountService accounts,
            CancellationToken cancellationToken) =>
            request.Roles.Length <= MaxGrants
                ? ToResult(await accounts.SetRolesAsync(id, ToGrants(request.Roles), cancellationToken))
                : Invalid());

        users.MapDelete("/{id:guid}", async (
            Guid id,
            AccountService accounts,
            CancellationToken cancellationToken) =>
            ToResult(await accounts.DeleteAsync(id, cancellationToken)));

        users.MapPost("/{id:guid}/invitation", async (
            Guid id,
            AccountService accounts,
            IOptions<PortalOptions> options,
            CancellationToken cancellationToken) =>
        {
            var (error, invitation) = await accounts.RenewInvitationAsync(id, cancellationToken);
            return error is null
                ? Results.Json(ToView(id, invitation!, options.Value), statusCode: StatusCodes.Status201Created)
                : ToProblem(error.Value);
        });

        users.MapDelete("/{id:guid}/sessions", async (
            Guid id,
            AccountService accounts,
            CancellationToken cancellationToken) =>
            ToResult(await accounts.RevokeSessionsAsync(id, cancellationToken)));

        users.MapDelete("/{id:guid}/otp", async (
            Guid id,
            HttpContext context,
            AccountService accounts,
            CancellationToken cancellationToken) =>
            ToResult(await accounts.ResetOtpAsync(
                id, context.Features.GetRequiredFeature<SignedInUser>().UserId, cancellationToken)));
    }

    public static bool IsEmail(string email) =>
        email.Trim() is { Length: > 0 and <= MaxEmailLength } trimmed
        && MailAddress.TryCreate(trimmed, out var address)
        && address.Address == trimmed;

    public static IResult ToProblem(AccountError error) => error switch
    {
        AccountError.NotFound => ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound),
        AccountError.EmailTaken => ApiErrors.Problem(StatusCodes.Status409Conflict, ApiErrors.EmailTaken),
        AccountError.LastAdmin => ApiErrors.Problem(StatusCodes.Status409Conflict, ApiErrors.LastAdmin),
        AccountError.AccountDisabled =>
            ApiErrors.Problem(StatusCodes.Status409Conflict, ApiErrors.AccountDisabled),
        AccountError.OtpSelfReset => ApiErrors.Problem(StatusCodes.Status409Conflict, ApiErrors.OtpSelfReset),
        AccountError.OtpNotActive => ApiErrors.Problem(StatusCodes.Status409Conflict, ApiErrors.OtpNotActive),
        AccountError.InvalidRoles => ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRoles),
        AccountError.InvitationInvalid =>
            ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvitationInvalid),
        AccountError.PasswordRejected =>
            ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.PasswordRejected),
        _ => throw new ArgumentOutOfRangeException(nameof(error), error, null),
    };

    private static IResult ToResult(AccountError? error) =>
        error is null ? Results.NoContent() : ToProblem(error.Value);

    private static IResult Invalid() =>
        ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest);

    private static bool IsName(string name) => name.Trim().Length is > 0 and <= MaxNameLength;

    private static List<Grant> ToGrants(GrantView[] roles) => [.. roles.Select(r => new Grant(r.Role, r.ShowId))];

    private static InvitationView ToView(Guid userId, IssuedInvitation invitation, PortalOptions options) =>
        new(userId, options.InvitationLink(invitation.Token), invitation.ExpiresAt);
}
