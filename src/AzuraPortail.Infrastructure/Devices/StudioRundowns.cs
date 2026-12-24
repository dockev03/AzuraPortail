using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Rundowns;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Devices;

public sealed record StudioRundownsView(int Version, DateOnly Date, IReadOnlyList<StudioRundown> Rundowns);

public sealed record StudioRundown(
    Guid Id,
    Guid BlockKey,
    string Show,
    string Kind,
    DateTimeOffset Start,
    DateTimeOffset End,
    bool Orphan,
    IReadOnlyList<StudioRundownLine> Lines);

/// <param name="PlanItemId">Écran ou chronique : le son est celui de cet élément du plan.</param>
/// <param name="Sound">Son libre, hors du plan. Jamais avec <paramref name="PlanItemId"/>.</param>
public sealed record StudioRundownLine(
    Guid Id,
    string Type,
    string Label,
    string? Artist,
    int DurationSeconds,
    DateTimeOffset Start,
    DateTimeOffset? FixedAt,
    bool ToCut,
    Guid? PlanItemId,
    StudioRundownSound? Sound);

public sealed record StudioRundownSound(
    Guid Id, string Role, int DurationMs, string Sha256, DateTimeOffset? ExpiresAt);

/// <summary>Les conducteurs préparés remis à AntennaLive (GRI-04, STU-04). Lecture seule, instants en UTC.</summary>
public sealed class StudioRundowns(PortalDbContext db, RundownService rundowns, StudioPlan plan)
{
    public async Task<StudioRundownsView> ReadAsync(
        Guid stationId, DateOnly date, CancellationToken cancellationToken)
    {
        var slots = (await rundowns.SlotsAsync(cancellationToken))
            .Where(s => s.Date == date && s.Prepared).ToList();
        var shows = await db.Shows.IgnoreQueryFilters()
            .ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
        var result = new List<StudioRundown>();
        foreach (var slot in slots)
        {
            if (await rundowns.SheetAsync(date, slot.BlockKey, cancellationToken) is not { } sheet)
            {
                continue;
            }

            var assetIds = sheet.Lines.Select(l => l.AudioAssetId).OfType<Guid>().Distinct().ToList();
            var chronicles = await ChroniclesAsync(stationId, slot, assetIds, cancellationToken);
            var sounds = await plan.FreeSounds().Where(a => assetIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, cancellationToken);
            result.Add(new(
                slot.RundownId!.Value, slot.BlockKey, shows.GetValueOrDefault(slot.ShowId, string.Empty), slot.Kind,
                slot.Start.ToUniversalTime(), slot.End.ToUniversalTime(), slot.Orphan,
                [.. sheet.Lines.Select(line =>
                {
                    var item = line.PlayoutItemId;
                    StudioRundownSound? sound = null;
                    if (line.AudioAssetId is { } asset)
                    {
                        if (chronicles.TryGetValue(asset, out var passages))
                        {
                            // Prévue deux fois dans le créneau : le passage le plus proche de la ligne.
                            item = passages.MinBy(p => (p.DueAt - line.Start).Duration()).ItemId;
                        }
                        else if (sounds.TryGetValue(asset, out var free))
                        {
                            sound = new(
                                free.CurrentVersionId!.Value, free.Kind, free.DurationMs!.Value, free.Sha256!,
                                free.ExpiresAt);
                        }
                    }

                    return new StudioRundownLine(
                        line.Id, line.Type, line.Label, line.Artist, line.DurationSeconds,
                        line.Start.ToUniversalTime(), line.FixedAt?.ToUniversalTime(), line.ToCut, item, sound);
                })]));
        }

        return new(StudioPlan.ContractVersion, date, result);
    }

    /// <summary>
    /// Passages au plan de chaque son de chronique prévus dans le créneau, et seulement là : un passage d'une
    /// autre heure serait prouvé à tort.
    /// </summary>
    private async Task<Dictionary<Guid, List<(Guid ItemId, DateTimeOffset DueAt)>>> ChroniclesAsync(
        Guid stationId, RundownSlot slot, List<Guid> assetIds, CancellationToken cancellationToken)
    {
        var (start, end) = (slot.Start.ToUniversalTime(), slot.End.ToUniversalTime());
        var segments = await db.Segments.AsNoTracking()
            .Where(s => assetIds.Contains(s.AudioAssetId) && s.PlayoutItemId != null
                && s.DueAt >= start && s.DueAt < end)
            .OrderBy(s => s.DueAt)
            .Select(s => new { s.AudioAssetId, s.DueAt, ItemId = s.PlayoutItemId!.Value })
            .ToListAsync(cancellationToken);
        var open = await plan.OpenItemsAsync(stationId, [.. segments.Select(s => s.ItemId)], cancellationToken);
        return segments.Where(s => open.Contains(s.ItemId)).GroupBy(s => s.AudioAssetId)
            .ToDictionary(g => g.Key, g => g.Select(s => (s.ItemId, s.DueAt)).ToList());
    }
}
