using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Archive;
using AzuraPortail.Core.Plays;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Ads;

/// <param name="At">Début prouvé, nul si le journal ne désigne plus le passage : jamais l'heure prévue.</param>
/// <param name="Extract">Période à tirer de l'archive, marge comprise. Nulle : pas de son disponible.</param>
/// <param name="OnStream">Faux : en direct sans direct vu sur le flux, l'archive ne dit rien du passage.</param>
public sealed record ProofAiring(
    Guid PlacementId, DateTimeOffset? At, string Spot, bool? IsLive, int? Listeners, ArchiveSpan? Extract,
    DateTimeOffset? EndedAt, int DurationMs, bool OnStream);

/// <param name="IsFinal">Campagne terminée et tous ses passages jugés.</param>
/// <param name="ClosureId">Nul : campagne non close, chiffres encore susceptibles de changer.</param>
public sealed record Proof(
    Campaign Campaign,
    string Advertiser,
    string Station,
    string? Slogan,
    string TimeZone,
    StationClock Clock,
    bool IsFinal,
    Guid? ClosureId,
    int Missed,
    int MadeGood,
    IReadOnlyList<ProofAiring> Airings);

/// <summary>Justificatif d'une campagne (PUB-09) : seuls les passages prouvés y figurent.</summary>
public sealed class AdProof(PortalDbContext db, ClosureReader closures, TimeProvider timeProvider)
{
    /// <summary>
    /// Le justificatif à montrer : le bilan figé et ses ajustements si la campagne est close. Nul si elle n'existe pas.
    /// </summary>
    public async Task<Proof?> OfAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        if (await closures.OfCampaignAsync(campaignId, cancellationToken) is not { } closure)
        {
            return await LiveAsync(campaignId, cancellationToken);
        }

        var campaign = await db.Campaigns.AsNoTracking().SingleAsync(c => c.Id == campaignId, cancellationToken);
        var content = closure.Content;
        var clock = StationClock.TryCreate(content.TimeZone, timeProvider)
            ?? throw new InvalidOperationException("Fuseau de la station inconnu.");
        var retained = closure.Retained;
        var (_, sources) = await ArchiveOfAsync(
            [.. retained.Where(a => a is { At: not null, EndedAt: not null })
                .Select(a => (a.At!.Value.ToUniversalTime(), a.EndedAt!.Value.ToUniversalTime()))],
            cancellationToken);
        var lateProofs = closure.Adjustments.Where(a => a.Kind == AdjustmentKind.LateProof)
            .Select(a => a.Airing.Id).ToHashSet();
        return new Proof(
            campaign,
            content.Advertiser.Name,
            content.Station,
            content.Slogan,
            content.TimeZone,
            clock,
            true,
            closure.Id,
            content.MissedIds.Count(id => !lateProofs.Contains(id)),
            content.MadeGoodIds.Count(id => !lateProofs.Contains(id)),
            [.. retained.Select(a => new ProofAiring(
                a.Id,
                a.At?.ToUniversalTime(),
                a.Spot,
                a.Mode is null ? null : a.Mode == "live",
                a.Listeners,
                // Figé : seul le son peut disparaître, avec la purge de l'archive.
                a is { OnStream: true, At: { } at, EndedAt: { } end }
                    ? ExtractOf(at.ToUniversalTime(), end.ToUniversalTime(), a.DurationMs, sources)
                    : null,
                a.EndedAt?.ToUniversalTime(),
                a.DurationMs,
                a.OnStream))]);
    }

    /// <summary>Le justificatif recalculé sur le journal. Nul si la campagne n'existe pas.</summary>
    public async Task<Proof?> LiveAsync(Guid campaignId, CancellationToken cancellationToken)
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
        var (gaps, sources) = await ArchiveOfAsync(
            [.. played.Select(p => (p.StartedAt, p.EndedAt))], cancellationToken);
        var readings = await ReadingsOfAsync(played, cancellationToken);
        var airings = proven.Select(a =>
        {
            var title = titles.GetValueOrDefault(a.Placement.SpotId, string.Empty);
            if (a.Play is not { } play)
            {
                return new ProofAiring(
                    a.Placement.Id, null, title, null, null, null, null, a.Placement.DurationMs, false);
            }

            var isStudio = play.Origin == PlayOrigin.Studio;
            var reading = AdProofRules.Nearest(readings, play.StartedAt, play.EndedAt);

            // En direct sans direct vu sur le flux (studio coupé d'Internet), ni le compte ni l'archive n'en disent rien.
            var isHeardOnStream = !isStudio || reading is { IsLive: true };
            // H24 comme direct : le relevé seul. Le chiffre de l'historique d'AzuraCast ne compte que les
            // connexions terminées pendant le titre (ADR-59).
            var counted = isHeardOnStream ? reading?.Listeners : null;
            return new ProofAiring(
                a.Placement.Id,
                play.StartedAt,
                title,
                isStudio,
                AdProofRules.Listeners(
                    counted,
                    reading?.IsRecorderListening
                        ?? AdProofRules.IsRecorderListening(gaps, play.StartedAt, play.EndedAt)),
                isHeardOnStream
                    ? ExtractOf(play.StartedAt, play.EndedAt, a.Placement.DurationMs, sources)
                    : null,
                play.EndedAt,
                a.Placement.DurationMs,
                isHeardOnStream);
        }).ToList();

        var today = clock.Today;
        var isOver = campaign.Status == CampaignStatus.Cancelled || campaign.EndDate < today;
        return new Proof(
            campaign,
            advertiser,
            station.Name,
            station.Slogan,
            station.TimeZone,
            clock,
            isOver && !placements.Any(p => p.Placement.Status == AdPlacementStatus.Planned),
            null,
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
        List<(DateTimeOffset Start, DateTimeOffset End)> plays, CancellationToken cancellationToken)
    {
        if (plays.Count == 0)
        {
            return ([], []);
        }

        var from = plays.Min(p => p.Start).AddHours(-2); // Plus long qu'aucun fichier.
        var to = plays.Max(p => p.End) + ArchiveRules.Margin;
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
    private static ArchiveSpan? ExtractOf(
        DateTimeOffset start, DateTimeOffset endedAt, int durationMs, List<ArchiveSource> sources)
    {
        var longest = start.AddMilliseconds(durationMs) + PlayoutRounding;
        var end = endedAt < longest ? endedAt : longest;
        var span = new ArchiveSpan(start - ArchiveRules.Margin, end + ArchiveRules.Margin);
        return ArchiveRules.Cover(sources, span) is null ? null : span;
    }

    private static readonly TimeSpan PlayoutRounding = TimeSpan.FromSeconds(1);
}
