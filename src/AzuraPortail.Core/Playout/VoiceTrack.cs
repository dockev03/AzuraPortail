using AzuraPortail.Core.Time;

namespace AzuraPortail.Core.Playout;

/// <summary>Programmation d'un son en H24, en heure locale de la station.</summary>
public sealed class VoiceTrack : StationEntity
{
    public required Guid ShowId { get; init; }
    public required Guid AudioAssetId { get; init; }
    public required Guid AudioVersionId { get; init; }
    public required string Title { get; init; }
    public required DateOnly Date { get; init; }
    public required TimeOnly Time { get; init; }
    public required DateOnly ValidTo { get; init; }
    public DayOfWeek[] Days { get; init; } = [];
    public DateTimeOffset? CancelledAt { get; set; }

    public IEnumerable<DateTimeOffset> Occurrences(StationClock clock, DateTimeOffset from, DateTimeOffset to)
    {
        if (Days.Length != 0)
        {
            return new WeeklyRecurrence(Days, Time, Date, ValidTo).Occurrences(clock, from, to).Select(o => o.Utc);
        }

        var dueAt = clock.Resolve(Date, Time).Utc;
        return dueAt >= from && dueAt < to ? [dueAt] : [];
    }
}
