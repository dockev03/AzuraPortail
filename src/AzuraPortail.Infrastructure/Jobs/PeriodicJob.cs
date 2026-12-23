using AzuraPortail.Core.Time;

namespace AzuraPortail.Infrastructure.Jobs;

/// <summary>Tâche périodique : à intervalle régulier, ou chaque jour à une heure de la station.</summary>
public sealed class PeriodicJob
{
    private readonly TimeSpan? _interval;
    private readonly WeeklyRecurrence? _daily;

    private PeriodicJob(string type, int maxAttempts, TimeSpan? interval, WeeklyRecurrence? daily)
    {
        Type = type;
        MaxAttempts = maxAttempts;
        _interval = interval;
        _daily = daily;
    }

    public string Type { get; }

    public int MaxAttempts { get; }

    /// <summary>Une seule tentative : le passage suivant sert de relance.</summary>
    public static PeriodicJob Every(string type, TimeSpan interval)
    {
        // La clé anti-doublon est à la seconde.
        ArgumentOutOfRangeException.ThrowIfLessThan(interval, TimeSpan.FromSeconds(1));
        return new(type, 1, interval, null);
    }

    public static PeriodicJob Daily(string type, TimeOnly time) =>
        new(type, JobQueue.DefaultMaxAttempts, null, new WeeklyRecurrence(Enum.GetValues<DayOfWeek>(), time));

    /// <summary>
    /// Dernier passage dû. Un seul est rattrapé après un arrêt. Null si l'heure de la station est inconnue.
    /// </summary>
    public DateTimeOffset? LatestSlot(DateTimeOffset now, StationClock? clock)
    {
        if (_interval is { } interval)
        {
            return new DateTimeOffset(now.UtcTicks - (now.UtcTicks % interval.Ticks), TimeSpan.Zero);
        }

        return clock is null
            ? null
            : _daily!.Occurrences(clock, now.AddDays(-2), now.AddTicks(1)).Last().Utc;
    }
}
