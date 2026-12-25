using System.Globalization;
using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audit;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Ads;
using AzuraPortail.Infrastructure.Archive;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.Features;

namespace AzuraPortail.Api;

/// <summary>Justificatif d'une campagne et extraits de ses passages (PUB-09).</summary>
public static partial class AdEndpoints
{
    /// <param name="At">À l'heure de la station. Nul : non disponible.</param>
    public sealed record ProofAiringView(
        Guid Id, DateTimeOffset? At, string Spot, bool? IsLive, int? Listeners, bool HasExtract);

    /// <param name="Airing">Passage ajouté ou retiré, à l'heure de la station.</param>
    public sealed record AdjustmentView(
        int Number, string Kind, DateTimeOffset At, DateTimeOffset? Airing, string Spot, string? Reason);

    public sealed record ClosureView(
        Guid Id, DateTimeOffset ClosedAt, bool CanAdjust, IReadOnlyList<AdjustmentView> Adjustments);

    /// <param name="CanExtract">La personne peut écouter les extraits de cette campagne.</param>
    /// <param name="CanClose">La personne peut clore la campagne maintenant.</param>
    public sealed record ProofView(
        bool IsFinal,
        bool CanExtract,
        bool CanClose,
        ClosureView? Closure,
        IReadOnlyList<ProofAiringView> Airings);

    private static void MapProof(RouteGroupBuilder proof)
    {
        proof.MapGet("", async (
            Guid id,
            HttpContext context,
            AdProof proofs,
            ClosureReader closures,
            CancellationToken cancellationToken) =>
        {
            if (await proofs.OfAsync(id, cancellationToken) is not { } found)
            {
                return NotFound();
            }

            var user = context.Features.GetRequiredFeature<SignedInUser>();
            var canExtract = ArchiveAccess.HearsCampaign(user.Rights, user.UserId, found.Campaign.CreatedById);
            var canDecide = user.Rights.Allows(PortalAction.ApproveCampaigns, AccessLevel.Write);
            var closure = await closures.OfCampaignAsync(id, cancellationToken);
            return Results.Ok(new ProofView(
                found.IsFinal,
                canExtract,
                canDecide && closure is null && found.IsFinal && found.Campaign.ApprovedAt is not null,
                closure is null
                    ? null
                    : new ClosureView(
                        closure.Id,
                        closure.ClosedAt,
                        canDecide,
                        [.. closure.Adjustments.Select(a => new AdjustmentView(
                            a.Number, a.Kind, a.At, a.Airing.At, a.Airing.Spot, a.Reason))]),
                [.. found.Airings.Select(a => new ProofAiringView(
                    a.PlacementId,
                    a.At is { } at ? found.Clock.ToLocal(at) : null,
                    a.Spot,
                    a.IsLive,
                    a.Listeners,
                    canExtract && a.Extract is not null))]));
        }).RequireAccess(PortalAction.Campaigns, AccessLevel.Read);

        proof.MapGet("/csv", (Guid id, HttpContext context, AdProof proofs, CancellationToken cancellationToken) =>
            DocumentAsync(id, "csv", "text/csv; charset=utf-8", AdProofDocument.ToCsv, context, proofs,
                cancellationToken))
            .RequireAccess(PortalAction.Campaigns, AccessLevel.Read);

        proof.MapGet("/pdf", (Guid id, HttpContext context, AdProof proofs, CancellationToken cancellationToken) =>
            DocumentAsync(id, "pdf", "application/pdf", AdProofDocument.ToPdf, context, proofs, cancellationToken))
            .RequireAccess(PortalAction.Campaigns, AccessLevel.Read);

        proof.MapGet("/airings/{airingId:guid}/audio", ExtractAsync)
            .RequireAccess(PortalAction.Campaigns, AccessLevel.Read);
    }

    private static async Task<IResult> DocumentAsync(
        Guid id,
        string extension,
        string type,
        Func<Proof, byte[]> render,
        HttpContext context,
        AdProof proofs,
        CancellationToken cancellationToken)
    {
        if (await proofs.OfAsync(id, cancellationToken) is not { } proof)
        {
            return NotFound();
        }

        var today = proof.Clock.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        context.Response.Headers.CacheControl = "private, no-store";
        context.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.File(render(proof), type, $"justificatif-{today}.{extension}");
    }

    /// <summary>La période vient de la preuve, jamais de la demande : on ne choisit que le passage.</summary>
    private static async Task<IResult> ExtractAsync(
        Guid id,
        Guid airingId,
        bool? download,
        HttpContext context,
        PortalDbContext db,
        AdProof proofs,
        ArchiveReader reader,
        AuditLog audit,
        CancellationToken cancellationToken)
    {
        if (await proofs.OfAsync(id, cancellationToken) is not { } proof)
        {
            return NotFound();
        }

        var user = context.Features.GetRequiredFeature<SignedInUser>();
        if (!ArchiveAccess.HearsCampaign(user.Rights, user.UserId, proof.Campaign.CreatedById))
        {
            return ApiErrors.Problem(StatusCodes.Status403Forbidden, ApiErrors.Forbidden);
        }

        if (proof.Airings.FirstOrDefault(a => a.PlacementId == airingId) is not { } airing)
        {
            return NotFound();
        }

        if (airing.Extract is not { } span || await reader.OpenAsync(span, cancellationToken) is not { } sound)
        {
            return ApiErrors.Problem(StatusCodes.Status409Conflict, ApiErrors.ArchiveGap);
        }

        string? name = null;
        if (download == true)
        {
            var local = proof.Clock.ToLocal(airing.At!.Value);
            name = local.ToString("'passage-'yyyy-MM-dd'_'HH'h'mm'm'ss", CultureInfo.InvariantCulture)
                + local.ToString("zzz", CultureInfo.InvariantCulture).Replace(":", "", StringComparison.Ordinal)
                + ".mp3";
            audit.Add(
                proof.Campaign.StationId, AuditActions.ArchiveExtracted, "campaign", id, proof.Campaign.Name,
                after: new { From = proof.Clock.ToLocal(span.Start), To = proof.Clock.ToLocal(span.End) });
            await db.SaveChangesAsync(cancellationToken);
        }

        context.Response.Headers.CacheControl = "private, no-store";
        context.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.Stream(sound, "audio/mpeg", name, enableRangeProcessing: true);
    }
}
