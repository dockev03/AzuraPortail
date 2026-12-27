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
    /// <summary>Titre de la bibliothèque joué juste avant la voix (VT-03). Nul, comme le suivant : voix seule.</summary>
    public Guid? PreviousTrackId { get; init; }

    public Guid? NextTrackId { get; init; }

    public DateTimeOffset? CancelledAt { get; set; }

    /// <summary>Un enchaînement a ses deux titres, différents, et une seule date.</summary>
    public static bool IsValidChain(Guid? previous, Guid? next, IReadOnlyCollection<DayOfWeek> days) =>
        (previous is null && next is null)
        || (previous is not null && next is not null && previous != next && days.Count == 0);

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
