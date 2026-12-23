namespace AzuraPortail.Core.Time;

/// <summary>Une occurrence, rattachée à la date locale prévue même si l'heure a été décalée.</summary>
public readonly record struct Occurrence(DateOnly Date, DateTimeOffset Utc, LocalTimeAdjustment Adjustment);

/// <summary>Récurrence en heure locale : jours de la semaine, heure, dates de validité incluses.</summary>
public sealed class WeeklyRecurrence
{
    private readonly HashSet<DayOfWeek> _days;

    public WeeklyRecurrence(
        IEnumerable<DayOfWeek> days,
        TimeOnly time,
        DateOnly? validFrom = null,
        DateOnly? validTo = null)
    {
        _days = [.. days];
        if (_days.Count == 0)
        {
            throw new ArgumentException("Au moins un jour est nécessaire.", nameof(days));
        }

        if (validTo < validFrom)
        {
            throw new ArgumentException("La fin précède le début.", nameof(validTo));
        }

        Time = time;
        ValidFrom = validFrom;
        ValidTo = validTo;
    }

    public IReadOnlySet<DayOfWeek> Days => _days;

    public TimeOnly Time { get; }

    public DateOnly? ValidFrom { get; }

    public DateOnly? ValidTo { get; }

    /// <summary>Occurrences de l'intervalle [from, to[, dans l'ordre.</summary>
    public IEnumerable<Occurrence> Occurrences(StationClock clock, DateTimeOffset from, DateTimeOffset to)
    {
        // Un jour de marge : un saut à minuit peut pousser une occurrence sur la date suivante.
        var first = clock.DateOf(from).AddDays(-1);
        var last = clock.DateOf(to);
        if (ValidFrom > first)
        {
            first = ValidFrom.Value;
        }

        if (ValidTo < last)
        {
            last = ValidTo.Value;
        }

        for (var date = first; date <= last; date = date.AddDays(1))
        {
            if (!_days.Contains(date.DayOfWeek))
            {
                continue;
            }

            var resolved = clock.Resolve(date, Time);
            if (resolved.Utc >= from && resolved.Utc < to)
            {
                yield return new Occurrence(date, resolved.Utc, resolved.Adjustment);
            }
        }
    }
}
