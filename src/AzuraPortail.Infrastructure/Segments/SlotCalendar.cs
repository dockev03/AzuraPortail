using AzuraPortail.Core;
using AzuraPortail.Core.Segments;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Segments;

/// <summary>Une date d'un rendez-vous, avec les chroniques placées à cette heure pour l'émission.</summary>
public sealed record SlotDate(SegmentSlot Slot, Show Show, Occurrence Occurrence, IReadOnlyList<Segment> Segments)
{
    /// <summary>Un son validé est prévu. En attente, refusé ou périmé : le créneau est vide.</summary>
    public bool IsFilled => Segments.Any(s => s.Status is SegmentStatus.Approved or SegmentStatus.Scheduled);

    /// <summary>La chronique est au plan : elle n'a plus besoin du secours.</summary>
    public bool IsSent => Segments.Any(s => s.PlayoutItemId is not null
        && s.Status is SegmentStatus.Approved or SegmentStatus.Scheduled);
}

public static class SlotCalendar
{
    /// <summary>Dates des rendez-vous des fiches actives, de <paramref name="from"/> inclus à <paramref name="to"/> exclu.</summary>
    public static async Task<List<SlotDate>> LoadAsync(
        PortalDbContext db, StationClock clock, DateTimeOffset from, DateTimeOffset to,
        CancellationToken cancellationToken)
    {
        var slots = await db.SegmentSlots.AsNoTracking().ToListAsync(cancellationToken);
        var shows = await db.Shows.AsNoTracking().Where(s => s.IsActive)
            .ToDictionaryAsync(s => s.Id, cancellationToken);
        var segments = await db.Segments.AsNoTracking()
            .Where(s => s.DueAt >= from && s.DueAt < to && s.Status != SegmentStatus.Withdrawn)
            .ToListAsync(cancellationToken);
        var placed = segments.ToLookup(s => (s.ShowId, s.DueAt));
        return
        [
            .. slots.Where(s => shows.ContainsKey(s.ShowId))
                .SelectMany(slot => new WeeklyRecurrence(slot.DayList(), slot.Time)
                    .Occurrences(clock, from, to)
                    .Select(o => new SlotDate(slot, shows[slot.ShowId], o, [.. placed[(slot.ShowId, o.Utc)]])))
                .OrderBy(d => d.Occurrence.Utc).ThenBy(d => d.Show.Name, StringComparer.Ordinal),
        ];
    }
}
