using System.Globalization;
using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Archive;
using AzuraPortail.Core.Plays;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Texts;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Ads;

/// <summary>Lit les preuves d'une campagne (PUB-09) : rien n'y vient du planning.</summary>
public sealed class AdReportReader(PortalDbContext db)
{
    /// <summary>Nul : campagne inconnue.</summary>
    public async Task<AdReport?> ReadAsync(Guid campaignId, StationClock clock, CancellationToken cancellationToken)
    {
        if (await db.Campaigns.AsNoTracking().SingleOrDefaultAsync(c => c.Id == campaignId, cancellationToken)
            is not { } campaign)
        {
            return null;
        }

        var advertiser = await db.Advertisers.IgnoreQueryFilters()
            .Where(a => a.Id == campaign.AdvertiserId).Select(a => a.Name).SingleAsync(cancellationToken);
        var placements = await db.AdPlacements.AsNoTracking()
            .Where(p => p.CampaignId == campaignId
                && (p.Status == AdPlacementStatus.Aired || p.Status == AdPlacementStatus.Missed
                    || p.Status == AdPlacementStatus.MadeGood))
            .ToListAsync(cancellationToken);
        var lines = await LinesAsync(
            [.. placements.Where(p => p.Status == AdPlacementStatus.Aired)], clock, cancellationToken);
        return new(
            campaign.Id, advertiser, campaign.Name, campaign.StartDate, campaign.EndDate, campaign.PlannedAirings,
            placements.Count(p => p.Status != AdPlacementStatus.Aired),
            placements.Count(p => p.Status == AdPlacementStatus.MadeGood),
            lines);
    }

    private async Task<List<AdReportLine>> LinesAsync(
        List<AdPlacement> aired, StationClock clock, CancellationToken cancellationToken)
    {
        var breakIds = aired.Select(p => p.AdBreakId).Distinct().ToList();
        var items = await db.AdBreaks.AsNoTracking().Where(b => breakIds.Contains(b.Id) && b.PlayoutItemId != null)
            .ToDictionaryAsync(b => b.Id, b => b.PlayoutItemId!.Value, cancellationToken);
        var itemIds = items.Values.ToList();
        var media = await db.PlayoutItems.IgnoreQueryFilters().AsNoTracking().Where(i => itemIds.Contains(i.Id))
            .SelectMany(i => i.Media, (i, m) => new { Item = i.Id, m.Position, m.AudioVersionId })
            .ToListAsync(cancellationToken);
        var positions = media.Where(m => m.AudioVersionId != null)
            .GroupBy(m => (m.Item, m.AudioVersionId!.Value))
            .ToDictionary(g => g.Key, g => g.Min(m => m.Position));
        var plays = (await db.Plays.AsNoTracking()
                .Where(p => p.PlanItemId != null && itemIds.Contains(p.PlanItemId.Value) && p.MediaPosition != null)
                .ToListAsync(cancellationToken))
            .ToLookup(p => (p.PlanItemId!.Value, p.MediaPosition!.Value));

        // Le plus long passage fait foi : un son coupé puis repris en a plusieurs.
        var proven = new List<(AdPlacement Placement, Play Play)>();
        foreach (var placement in aired)
        {
            if (placement.AudioVersionId is { } version
                && items.TryGetValue(placement.AdBreakId, out var item)
                && positions.TryGetValue((item, version), out var position)
                && plays[(item, position)].OrderByDescending(p => p.EndedAt - p.StartedAt).ThenBy(p => p.StartedAt)
                    .FirstOrDefault() is { } play)
            {
                proven.Add((placement, play));
            }
        }

        if (proven.Count == 0)
        {
            return [];
        }

        var first = proven.Min(p => p.Play.StartedAt);
        var last = proven.Max(p => p.Play.EndedAt);
        var sampleFrom = first - ListenerSample.Tolerance;
        var sampleTo = last + ListenerSample.Tolerance;
        var samples = (await db.ListenerSamples.AsNoTracking().Where(s => s.At >= sampleFrom && s.At <= sampleTo)
                .ToListAsync(cancellationToken))
            .ToLookup(s => Minute(s.At));
        var filesFrom = first.AddHours(-2); // Plus long qu'aucun fichier.
        var filesTo = last + ArchiveRules.Margin;
        var files = (await db.ArchiveHours.AsNoTracking()
                .Where(h => h.StartedAt >= filesFrom && h.StartedAt < filesTo)
                .ToListAsync(cancellationToken))
            .Select(h => new ArchiveSource(h.Id, h.StartedAt, h.EndedAt))
            .OrderBy(f => f.Start)
            .ToList();
        var versionIds = proven.Select(p => p.Placement.AudioVersionId!.Value).Distinct().ToList();
        var sounds = await db.AudioVersions.IgnoreQueryFilters().AsNoTracking()
            .Where(v => versionIds.Contains(v.Id))
            .Join(db.AudioAssets.IgnoreQueryFilters(), v => v.AssetId, a => a.Id,
                (v, a) => new { v.Id, v.Number, a.Title })
            .ToDictionaryAsync(s => s.Id, cancellationToken);

        return
        [
            .. proven.OrderBy(p => p.Play.StartedAt).ThenBy(p => p.Placement.Id).Select(p =>
            {
                var (placement, play) = p;
                var minute = Minute(play.StartedAt);
                var near = samples[minute - 1].Concat(samples[minute]).Concat(samples[minute + 1]);
                var live = play.Origin == PlayOrigin.Studio;
                var sample = ListenerSample.Nearest(near, play.StartedAt, live);
                var listeners = live ? sample?.Listeners : play.Listeners;
                var sound = sounds[placement.AudioVersionId!.Value];
                var span = ExtractSpan(play.StartedAt, play.EndedAt);
                var from = span.Start.AddHours(-2);
                return new AdReportLine(
                    placement.Id,
                    clock.ToLocal(play.StartedAt),
                    clock.ToLocal(play.EndedAt),
                    sound.Title,
                    sound.Number,
                    placement.PlayedMs ?? 0,
                    play.Origin,
                    listeners is { } count ? ListenerSample.Audience(count, sample) : null,
                    // En direct sans relevé, le flux en ligne ne portait peut-être pas le studio : pas d'extrait.
                    (!live || sample is not null)
                        && ArchiveRules.Cover(files.Where(f => f.Start >= from && f.Start < span.End), span) != null);
            }),
        ];
    }

    /// <summary>Le passage, avec la marge de l'archive de chaque côté.</summary>
    public static ArchiveSpan ExtractSpan(DateTimeOffset start, DateTimeOffset end) =>
        new(start.ToUniversalTime() - ArchiveRules.Margin, end.ToUniversalTime() + ArchiveRules.Margin);

    private static long Minute(DateTimeOffset instant) => instant.UtcTicks / TimeSpan.TicksPerMinute;

    /// <summary>Colonnes du justificatif, communes au PDF et au CSV.</summary>
    public static IReadOnlyList<string> Headers() =>
    [
        .. new[] { "date", "time", "offset", "spot", "version", "duration", "origin", "listeners" }
            .Select(key => ServerTexts.Get($"report.{key}")),
    ];

    public static IReadOnlyList<string> Cells(AdReportLine line)
    {
        var french = CultureInfo.GetCultureInfo("fr-FR");
        return
        [
            line.Start.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture),
            line.Start.ToString("HH':'mm':'ss", CultureInfo.InvariantCulture),
            // Distingue les deux « 2h30 » du passage à l'heure d'hiver.
            "UTC" + line.Start.ToString("zzz", CultureInfo.InvariantCulture),
            line.Spot,
            line.Version?.ToString(CultureInfo.InvariantCulture) ?? "",
            (line.PlayedMs / 1000d).ToString("0.0", french),
            ServerTexts.Get($"report.origin.{line.Origin}"),
            line.Listeners?.ToString(CultureInfo.InvariantCulture) ?? ServerTexts.Get("report.unavailable"),
        ];
    }

    public static byte[] ToCsv(AdReport report) => Csv.Write([Headers(), .. report.Lines.Select(Cells)]);
}
