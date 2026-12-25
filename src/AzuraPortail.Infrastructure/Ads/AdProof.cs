using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Archive;
using AzuraPortail.Core.Plays;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Ads;

/// <param name="At">Début prouvé, nul si le journal ne désigne plus le passage : jamais l'heure prévue.</param>
/// <param name="Extract">Période à tirer de l'archive, marge comprise. Nulle : pas de son disponible.</param>
public sealed record ProofAiring(
    Guid PlacementId, DateTimeOffset? At, string Spot, bool? IsLive, int? Listeners, ArchiveSpan? Extract);

/// <param name="IsFinal">Campagne terminée et tous ses passages jugés. La clôture (08c) figera le reste.</param>
public sealed record Proof(
    Campaign Campaign,
    string Advertiser,
    string Station,
    string? Slogan,
    StationClock Clock,
    bool IsFinal,
    int Missed,
    int MadeGood,
    IReadOnlyList<ProofAiring> Airings);

/// <summary>Justificatif d'une campagne (PUB-09) : seuls les passages prouvés y figurent.</summary>
public sealed class AdProof(PortalDbContext db, TimeProvider timeProvider)
{
    /// <summary>Nul si la campagne n'existe pas.</summary>
    public async Task<Proof?> OfAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        if (await db.Campaigns.AsNoTracking().SingleOrDefaultAsync(c => c.Id == campaignId, cancellationToken)
            is not { } campaign)
        {
            return null;
        }

        var station = await db.Stations.AsNoTracking().OrderBy(s => s.CreatedAt).FirstAsync(cancellationToken);
        var clock = StationClock.TryCreate(station.TimeZone, timeProvider)
            ?? throw new InvalidOperationException("Fuseau de la station inconnu.");
        var advertiser = await db.Advertisers.IgnoreQueryFilters().Where(a => a.Id == campaign.AdvertiserId)
            .Select(a => a.Name).SingleAsync(cancellationToken);
        var placements = await db.AdPlacements.AsNoTracking().Where(p => p.CampaignId == campaignId)
            .Join(db.AdBreaks, p => p.AdBreakId, b => b.Id, (p, b) => new { Placement = p, b.PlayoutItemId, b.DueAt })
            .ToListAsync(cancellationToken);
        var aired = placements.Where(p => p.Placement.Status == AdPlacementStatus.Aired).ToList();

        var itemIds = aired.Select(a => a.PlayoutItemId).OfType<Guid>().Distinct().ToList();
        var positions = (await db.PlayoutItems.IgnoreQueryFilters().AsNoTracking()
                .Where(i => itemIds.Contains(i.Id))
                .Select(i => new { i.Id, i.Media })
                .ToListAsync(cancellationToken))
            .ToDictionary(i => i.Id, i => i.Media);
        var plays = (await db.Plays.AsNoTracking()
                .Where(p => p.PlanItemId != null && itemIds.Contains(p.PlanItemId.Value))
                .ToListAsync(cancellationToken))
            .ToLookup(p => (p.PlanItemId!.Value, p.MediaPosition ?? -1));

        var spotIds = aired.Select(a => a.Placement.SpotId).Distinct().ToList();
        var titles = await db.Spots.IgnoreQueryFilters().AsNoTracking().Where(s => spotIds.Contains(s.Id))
            .Join(db.AudioAssets.IgnoreQueryFilters(), s => s.AudioAssetId, a => a.Id, (s, a) => new { s.Id, a.Title })
            .ToDictionaryAsync(s => s.Id, s => s.Title, cancellationToken);

        var proven = aired.Select(a =>
        {
            Play? play = null;
            if (a.PlayoutItemId is { } item && positions.TryGetValue(item, out var media)
                && media.FirstOrDefault(m => m.AudioVersionId == a.Placement.AudioVersionId) is { } sound)
            {
                // Comme la preuve (PlayoutProof) : la lecture la plus longue est celle qui compte.
                play = plays[(item, sound.Position)]
                    .OrderByDescending(p => p.EndedAt - p.StartedAt).ThenBy(p => p.StartedAt)
                    .FirstOrDefault();
            }

            return (a.Placement, a.DueAt, Play: play);
        })
        .OrderBy(a => a.Play?.StartedAt ?? a.DueAt).ThenBy(a => a.Placement.Id)
        .ToList();

        var played = proven.Select(a => a.Play).OfType<Play>().ToList();
        var (gaps, sources) = await ArchiveOfAsync(played, cancellationToken);
        var readings = await ReadingsOfAsync(played, cancellationToken);
        var airings = proven.Select(a =>
        {
            var title = titles.GetValueOrDefault(a.Placement.SpotId, string.Empty);
            if (a.Play is not { } play)
            {
                return new ProofAiring(a.Placement.Id, null, title, null, null, null);
            }

            var isStudio = play.Origin == PlayOrigin.Studio;
            var reading = AdProofRules.Nearest(readings, play.StartedAt, play.EndedAt);

            // En direct sans direct vu sur le flux (studio coupé d'Internet), ni le compte ni l'archive n'en disent rien.
            var isHeardOnStream = !isStudio || reading is { IsLive: true };
            var counted = isStudio ? (isHeardOnStream ? reading!.Value.Listeners : (int?)null) : play.Listeners;
            return new ProofAiring(
                a.Placement.Id,
                play.StartedAt,
                title,
                isStudio,
                AdProofRules.Listeners(
                    counted,
                    reading?.IsRecorderListening
                        ?? AdProofRules.IsRecorderListening(gaps, play.StartedAt, play.EndedAt)),
                isHeardOnStream ? ExtractOf(play, a.Placement.DurationMs, sources) : null);
        }).ToList();

        var today = clock.Today;
        var isOver = campaign.Status == CampaignStatus.Cancelled || campaign.EndDate < today;
        return new Proof(
            campaign,
            advertiser,
            station.Name,
            station.Slogan,
            clock,
            isOver && !placements.Any(p => p.Placement.Status == AdPlacementStatus.Planned),
            placements.Count(p => p.Placement.Status == AdPlacementStatus.Missed),
            placements.Count(p => p.Placement.Status == AdPlacementStatus.MadeGood),
            airings);
    }

    private async Task<List<ListenerReading>> ReadingsOfAsync(List<Play> plays, CancellationToken cancellationToken)
    {
        if (plays.Count == 0)
        {
            return [];
        }

        var from = plays.Min(p => p.StartedAt) - AdProofRules.SampleReach;
        var to = plays.Max(p => p.EndedAt) + AdProofRules.SampleReach;
        return await db.ListenerSamples.AsNoTracking()
            .Where(s => s.At >= from && s.At <= to)
            .Select(s => new ListenerReading(s.At, s.Listeners, s.IsLive, s.IsRecorderListening))
            .ToListAsync(cancellationToken);
    }

    private async Task<(List<RecorderGap> Gaps, List<ArchiveSource> Sources)> ArchiveOfAsync(
        List<Play> plays, CancellationToken cancellationToken)
    {
        if (plays.Count == 0)
        {
            return ([], []);
        }

        var from = plays.Min(p => p.StartedAt).AddHours(-2); // Plus long qu'aucun fichier.
        var to = plays.Max(p => p.EndedAt) + ArchiveRules.Margin;
        var gaps = await db.ArchiveGaps.AsNoTracking()
            .Where(g => g.StartedAt < to && (g.EndedAt == null || g.EndedAt > from))
            .Select(g => new RecorderGap(g.StartedAt, g.EndedAt, g.Cause))
            .ToListAsync(cancellationToken);
        var hours = await db.ArchiveHours.AsNoTracking()
            .Where(h => h.StartedAt >= from && h.StartedAt < to)
            .ToListAsync(cancellationToken);
        return (gaps, [.. hours.Select(h => new ArchiveSource(h.Id, h.StartedAt, h.EndedAt))]);
    }

    /// <summary>
    /// Le spot et 10 s de chaque côté, jamais plus : un journal trop long ne doit pas ouvrir le reste de l'antenne.
    /// </summary>
    private static ArchiveSpan? ExtractOf(Play play, int durationMs, List<ArchiveSource> sources)
    {
        var longest = play.StartedAt.AddMilliseconds(durationMs) + PlayoutRounding;
        var end = play.EndedAt < longest ? play.EndedAt : longest;
        var span = new ArchiveSpan(play.StartedAt - ArchiveRules.Margin, end + ArchiveRules.Margin);
        return ArchiveRules.Cover(sources, span) is null ? null : span;
    }

    private static readonly TimeSpan PlayoutRounding = TimeSpan.FromSeconds(1);
}
