using System.Globalization;
using System.Text.Json;
using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Ads;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Ads;
using Microsoft.AspNetCore.Http.Features;

namespace AzuraPortail.Api;

/// <summary>Clôture, ajustements et export des campagnes closes (PUB-10).</summary>
public static partial class AdEndpoints
{
    /// <summary>Le même document pour l'export du portail et l'API de facturation.</summary>
    /// <param name="Closure">Bilan figé, tel qu'enregistré.</param>
    /// <param name="AiredAfterAdjustments">Passages retenus, ajustements compris.</param>
    public sealed record ClosureExport(
        Guid ClosureId,
        DateTimeOffset ClosedAt,
        JsonElement Closure,
        IReadOnlyList<Adjustment> Adjustments,
        int AiredAfterAdjustments);

    public sealed record WithdrawalRequest(Guid AiringId, string Reason);

    internal static ClosureExport Export(Closure closure)
    {
        using var stored = JsonDocument.Parse(closure.Stored);
        return new ClosureExport(
            closure.Id, closure.ClosedAt, stored.RootElement.Clone(), closure.Adjustments, closure.Retained.Count);
    }

    private static void MapClosure(RouteGroupBuilder closure)
    {
        closure.MapPost("", async (
            Guid id, HttpContext context, AdClosures closures, CancellationToken cancellationToken) =>
            Result(await closures.CloseAsync(
                id, context.Features.GetRequiredFeature<SignedInUser>().UserId, cancellationToken)))
            .RequireAccess(PortalAction.ApproveCampaigns, AccessLevel.Write);

        closure.MapPost("/adjustments", async (
            Guid id,
            WithdrawalRequest request,
            HttpContext context,
            AdClosures closures,
            CancellationToken cancellationToken) =>
        {
            if (Clean(request.Reason) is not { Length: <= AdClosureRules.MaxReasonLength } reason)
            {
                return Invalid();
            }

            return Result(await closures.WithdrawAsync(
                id, request.AiringId, reason, context.Features.GetRequiredFeature<SignedInUser>().UserId,
                cancellationToken));
        }).RequireAccess(PortalAction.ApproveCampaigns, AccessLevel.Write);

        closure.MapGet("/json", async (
            Guid id, HttpContext context, ClosureReader reader, CancellationToken cancellationToken) =>
        {
            if (await reader.OfCampaignAsync(id, cancellationToken) is not { } found)
            {
                return NotFound();
            }

            Attach(context, "json", found.ClosedAt);
            return Results.Ok(Export(found));
        }).RequireAccess(PortalAction.Campaigns, AccessLevel.Read);

        closure.MapGet("/csv", async (
            Guid id, HttpContext context, ClosureReader reader, CancellationToken cancellationToken) =>
        {
            if (await reader.OfCampaignAsync(id, cancellationToken) is not { } found)
            {
                return NotFound();
            }

            Attach(context, "csv", found.ClosedAt);
            return Results.Bytes(ClosureDocument.ToCsv([found]), "text/csv; charset=utf-8");
        }).RequireAccess(PortalAction.Campaigns, AccessLevel.Read);
    }

    /// <summary>Toutes les campagnes closes d'un coup.</summary>
    private static void MapClosures(RouteGroupBuilder all)
    {
        all.MapGet("/json", async (HttpContext context, ClosureReader reader, CancellationToken cancellationToken) =>
        {
            var found = await reader.AllAsync(cancellationToken);
            Attach(context, "json", null);
            return Results.Ok(found.Select(Export).ToList());
        }).RequireAccess(PortalAction.Campaigns, AccessLevel.Read);

        all.MapGet("/csv", async (HttpContext context, ClosureReader reader, CancellationToken cancellationToken) =>
        {
            var found = await reader.AllAsync(cancellationToken);
            Attach(context, "csv", null);
            return Results.Bytes(ClosureDocument.ToCsv(found), "text/csv; charset=utf-8");
        }).RequireAccess(PortalAction.Campaigns, AccessLevel.Read);
    }

    private static void Attach(HttpContext context, string extension, DateTimeOffset? closedAt)
    {
        var name = closedAt is { } at
            ? $"cloture-{at.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.{extension}"
            : $"clotures.{extension}";
        context.Response.Headers.ContentDisposition = $"attachment; filename=\"{name}\"";
        context.Response.Headers.CacheControl = "private, no-store";
        context.Response.Headers.XContentTypeOptions = "nosniff";
    }

    private static IResult Result(ClosureOutcome outcome) => outcome switch
    {
        ClosureOutcome.Done => Results.NoContent(),
        ClosureOutcome.NotFound => NotFound(),
        ClosureOutcome.NotFinal => Conflict(AdErrors.CampaignNotFinal),
        _ => Conflict(AdErrors.CampaignState),
    };
}
