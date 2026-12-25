using System.Text.Json;
using AzuraPortail.Core.Ads;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Ads;

public enum ClosureOutcome
{
    Done,
    NotFound,

    /// <summary>Déjà close, ou jamais validée.</summary>
    WrongState,

    /// <summary>Campagne en cours, ou passages encore à juger.</summary>
    NotFinal,
}

/// <param name="At">Instant de l'ajustement, à l'heure de la station.</param>
public sealed record Adjustment(
    int Number, string Kind, DateTimeOffset At, ClosedAiring Airing, string? Reason);

/// <param name="Stored">Bilan tel qu'enregistré, rendu à l'identique à chaque lecture.</param>
public sealed record Closure(
    Guid Id, DateTimeOffset ClosedAt, ClosureContent Content, string Stored, IReadOnlyList<Adjustment> Adjustments)
{
    public IReadOnlyList<ClosedAiring> Retained =>
        AdClosureRules.Retained(Content.Airings, Adjustments.Select(a => (a.Kind, a.Airing)));
}

/// <summary>Lecture des clôtures, avec leurs ajustements.</summary>
public sealed class ClosureReader(PortalDbContext db)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web);

    public async Task<Closure?> OfCampaignAsync(Guid campaignId, CancellationToken cancellationToken) =>
        (await ReadAsync(db.CampaignClosures.Where(c => c.CampaignId == campaignId), cancellationToken))
        .SingleOrDefault();

    public async Task<Closure?> FindAsync(Guid closureId, CancellationToken cancellationToken) =>
        (await ReadAsync(db.CampaignClosures.Where(c => c.Id == closureId), cancellationToken)).SingleOrDefault();

    /// <summary>Toutes les clôtures, de la plus ancienne à la plus récente.</summary>
    public Task<List<Closure>> AllAsync(CancellationToken cancellationToken) =>
        ReadAsync(db.CampaignClosures, cancellationToken);

    private async Task<List<Closure>> ReadAsync(
        IQueryable<CampaignClosure> query, CancellationToken cancellationToken)
    {
        var closures = await query.AsNoTracking().OrderBy(c => c.ClosedAt).ThenBy(c => c.Id)
            .ToListAsync(cancellationToken);
        if (closures.Count == 0)
        {
            return [];
        }

        var ids = closures.Select(c => c.Id).ToList();
        var adjustments = (await db.CampaignAdjustments.AsNoTracking().Where(a => ids.Contains(a.ClosureId))
                .OrderBy(a => a.Number).ToListAsync(cancellationToken))
            .ToLookup(a => a.ClosureId);
        return [.. closures.Select(c =>
        {
            var content = JsonSerializer.Deserialize<ClosureContent>(c.Content, Json)!;
            var zone = TimeZoneInfo.FindSystemTimeZoneById(content.TimeZone);
            return new Closure(
                c.Id,
                TimeZoneInfo.ConvertTime(c.ClosedAt, zone),
                content,
                c.Content,
                [.. adjustments[c.Id].Select(a => new Adjustment(
                    a.Number,
                    a.Kind,
                    TimeZoneInfo.ConvertTime(a.CreatedAt, zone),
                    JsonSerializer.Deserialize<ClosedAiring>(a.Airing, Json)!,
                    a.Reason))]);
        })];
    }
}
