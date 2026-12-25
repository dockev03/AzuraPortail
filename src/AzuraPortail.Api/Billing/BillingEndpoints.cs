using AzuraPortail.Infrastructure.Ads;

namespace AzuraPortail.Api.Billing;

/// <summary>
/// API de lecture pour l'outil de facturation (PUB-10), contrat dans <c>docs/api/facturation-v1.md</c>. Une clé
/// n'ouvre que ces routes, et elles ne connaissent que les campagnes closes.
/// </summary>
public static class BillingEndpoints
{
    public sealed record ClosureSummary(
        Guid ClosureId,
        DateTimeOffset ClosedAt,
        Guid CampaignId,
        string Campaign,
        string? CampaignRef,
        string Advertiser,
        string? AdvertiserRef,
        int Adjustments,
        int AiredAfterAdjustments);

    public static void MapBilling(this IEndpointRouteBuilder routes)
    {
        var billing = routes.MapGroup("/api/billing/v1").RequireAuthorization(policy => policy
            .AddAuthenticationSchemes(ApiKeyAuthentication.SchemeName)
            .AddRequirements(new ApiKeyRequirement()));

        billing.MapGet("/closures", async (ClosureReader reader, CancellationToken cancellationToken) =>
            (await reader.AllAsync(cancellationToken)).Select(c => new ClosureSummary(
                c.Id,
                c.ClosedAt,
                c.Content.Campaign.Id,
                c.Content.Campaign.Name,
                c.Content.Campaign.ExternalRef,
                c.Content.Advertiser.Name,
                c.Content.Advertiser.ExternalRef,
                c.Adjustments.Count,
                c.Retained.Count)).ToList());

        billing.MapGet("/closures/{id:guid}", async (
            Guid id, ClosureReader reader, CancellationToken cancellationToken) =>
            await reader.FindAsync(id, cancellationToken) is { } found
                ? Results.Ok(AdEndpoints.Export(found))
                : ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound));
    }
}
