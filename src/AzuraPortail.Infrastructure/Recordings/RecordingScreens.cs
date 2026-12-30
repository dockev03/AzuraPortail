using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Recordings;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Ads;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Recordings;

/// <summary>Écrans et chroniques souples du plan qui tombent pendant une émission enregistrée, et leur coupure.</summary>
public sealed class RecordingScreens(PortalDbContext db, AdRuleBook rules)
{
    /// <summary>Tous ceux dus pendant l'émission, même si elle dépasse son créneau. Dans l'ordre.</summary>
    public async Task<List<PlayoutItem>> DueAsync(
        Guid stationId, DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken) =>
        await db.PlayoutItems.AsNoTracking().Include(i => i.Media)
            .Where(i => i.StationId == stationId && i.Status != PlayoutStatus.Cancelled
                && i.DueAt < end && i.WindowEnd >= start
                && (i.DueAt >= start || i.Status == PlayoutStatus.Planned || i.Status == PlayoutStatus.Synced)
                && (i.Source == PlayoutSource.AdBreak
                    || ((i.Source == PlayoutSource.Segment || i.Source == PlayoutSource.Fallback)
                        && i.Mode == PlayoutMode.Soft)))
            .OrderBy(i => i.DueAt).ThenBy(i => i.Id)
            .ToListAsync(cancellationToken);

    public async Task<(AiringPlan Plan, IReadOnlyList<PlayoutItem> Screens)> PlanAsync(
        Guid stationId, IReadOnlyList<AiringPart> parts, DateTimeOffset start, DateTimeOffset end, StationClock clock,
        CancellationToken cancellationToken)
    {
        var over = start + parts.Aggregate(TimeSpan.Zero, (sum, part) => sum + part.Duration);
        // Les écrans allongent l'émission : une heure de marge couvre ceux qu'ils font entrer. Le calcul trie.
        var due = await DueAsync(stationId, start, (over > end ? over : end).AddHours(1), cancellationToken);
        var ids = due.Where(i => i.Source == PlayoutSource.AdBreak).Select(i => (Guid?)i.Id).ToList();
        var ads = ids.Count == 0 ? [] : await db.AdBreaks.AsNoTracking().Include(b => b.Placements)
            .Where(b => ids.Contains(b.PlayoutItemId))
            .ToDictionaryAsync(b => b.PlayoutItemId!.Value, cancellationToken);
        var clearance = ads.Count == 0 ? null
            : await AdClearance.LoadAsync(db, rules, stationId, clock, cancellationToken);
        var plan = AiringPlan.Make(parts, start, end, due.Select(i => new AiringScreen(
            i.Id, i.Source == PlayoutSource.AdBreak, i.DueAt,
            ads.TryGetValue(i.Id, out var ad) ? clearance!.EarliestAt(ad) : i.DueAt - (i.WindowEnd - i.DueAt),
            i.WindowEnd,
            i.DueAt < start ? TimeSpan.Zero : i.Duration))); // Dû avant : l'AutoDJ l'a sans doute déjà passé.
        return (plan, [.. due.Where(i => i.DueAt >= start && i.DueAt < (plan.EndsAt > end ? plan.EndsAt : end))]);
    }
}
