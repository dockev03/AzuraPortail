using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Setup;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Branding;
using AzuraPortail.Infrastructure.Mail;
using AzuraPortail.Infrastructure.Setup;
using AzuraPortail.Infrastructure.Texts;
using Microsoft.AspNetCore.Http.Features;

namespace AzuraPortail.Api;

/// <summary>Assistant de première configuration (INS-05), réservé à l'admin. Aucune route ouverte.</summary>
public static class SetupEndpoints
{
    /// <summary>Limite des essais de liaison, par personne.</summary>
    public const string TestThrottle = "setup";

    public sealed record SetupView(
        IReadOnlyList<SetupStep> Done,
        bool Completed,
        bool Dismissed,
        int Admins,
        AzuraCastSettingsView Azuracast,
        MailSettingsView Mail);

    public sealed record DismissRequest(bool Dismissed);

    public sealed record AzuraCastTestView(bool Ok, IReadOnlyList<LinkCheck> Checks);

    public sealed record MailTestView(bool Ok, string? Code, string To);

    public static void MapSetup(this IEndpointRouteBuilder routes)
    {
        var setup = routes.MapGroup("/api/settings/setup");

        setup.MapGet("", async (SetupService service, LinkTests links, CancellationToken cancellationToken) =>
            await service.FindAsync(cancellationToken) is { } state
                ? Results.Ok(new SetupView(
                    SetupSteps.In(state.Done),
                    SetupSteps.Complete(state.Done),
                    state.Dismissed,
                    state.Admins,
                    links.AzuraCastSettings,
                    links.MailSettings))
                : ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound))
            .RequireAccess(PortalAction.ManageSettings, AccessLevel.Read);

        setup.MapPut("/steps/{step}", async (
            string step, SetupService service, CancellationToken cancellationToken) =>
        {
            var found = SetupSteps.All.FirstOrDefault(
                s => SetupSteps.ConfirmedByHand(s) && string.Equals(s.ToString(), step, StringComparison.OrdinalIgnoreCase));
            if (found == SetupStep.None)
            {
                return ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest);
            }

            await service.SetStepAsync(found, done: true, cancellationToken);
            return Results.NoContent();
        }).RequireAccess(PortalAction.ManageSettings, AccessLevel.Write);

        setup.MapPut("/dismissed", async (
            DismissRequest request, SetupService service, CancellationToken cancellationToken) =>
        {
            await service.SetDismissedAsync(request.Dismissed, cancellationToken);
            return Results.NoContent();
        }).RequireAccess(PortalAction.ManageSettings, AccessLevel.Write);

        setup.MapPost("/tests/azuracast", async (
            HttpContext context,
            SetupService service,
            LinkTests links,
            [FromKeyedServices(TestThrottle)] LoginThrottle throttle,
            CancellationToken cancellationToken) =>
        {
            if (!TryTest(context, throttle))
            {
                return TooMany();
            }

            var checks = await links.AzuraCastAsync(cancellationToken);
            var failure = checks.FirstOrDefault(c => c.Code is not null)?.Code;
            await service.RecordTestAsync(SetupStep.Azuracast, failure, cancellationToken);
            return Results.Ok(new AzuraCastTestView(failure is null, checks));
        }).RequireAccess(PortalAction.ManageSettings, AccessLevel.Write);

        // Le destinataire est la personne connectée : l'essai ne peut pas servir à écrire à un tiers.
        setup.MapPost("/tests/mail", async (
            HttpContext context,
            SetupService service,
            LinkTests links,
            StationSettingsService stations,
            [FromKeyedServices(TestThrottle)] LoginThrottle throttle,
            CancellationToken cancellationToken) =>
        {
            if (!TryTest(context, throttle))
            {
                return TooMany();
            }

            var user = context.Features.GetRequiredFeature<SignedInUser>();
            if (await stations.FindAsync(cancellationToken) is not { } station)
            {
                return ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound);
            }

            var message = new OutgoingMail(
                user.Email,
                user.Name,
                station.Name,
                ServerTexts.Find("mail.test.subject")!.Replace("{station}", station.Name, StringComparison.Ordinal),
                ServerTexts.Find("mail.test.body")!.Replace("{station}", station.Name, StringComparison.Ordinal));
            var failure = await links.MailAsync(message, cancellationToken);
            await service.RecordTestAsync(SetupStep.Mail, failure, cancellationToken);
            return Results.Ok(new MailTestView(failure is null, failure, user.Email));
        }).RequireAccess(PortalAction.ManageSettings, AccessLevel.Write);
    }

    private static bool TryTest(HttpContext context, LoginThrottle throttle) =>
        throttle.TryEnterAccount(context.Features.GetRequiredFeature<SignedInUser>().UserId.ToString());

    private static IResult TooMany() =>
        ApiErrors.Problem(StatusCodes.Status429TooManyRequests, ApiErrors.TooManyAttempts);
}
