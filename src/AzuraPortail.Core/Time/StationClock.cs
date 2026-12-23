namespace AzuraPortail.Core.Time;

/// <summary>Ce qu'un changement d'heure a fait à une heure locale demandée.</summary>
public enum LocalTimeAdjustment
{
    None,

    /// <summary>L'heure n'existe pas ce jour-là : premier instant après le saut. À signaler à l'utilisateur.</summary>
    ShiftedAfterGap,

    /// <summary>L'heure existe deux fois : seule la première est retenue.</summary>
    FirstOfRepeated,
}

public readonly record struct ResolvedTime(DateTimeOffset Utc, LocalTimeAdjustment Adjustment);

/// <summary>Journée de diffusion, de 0h à 24h heure de la station. Fin exclue.</summary>
public readonly record struct BroadcastDay(DateOnly Date, DateTimeOffset StartUtc, DateTimeOffset EndUtc);

/// <summary>Heure de la station. Seul endroit où une heure locale devient un instant.</summary>
public sealed class StationClock
{
    // Assez large pour encadrer un changement d'heure quel que soit le décalage du fuseau.
    private static readonly TimeSpan _transitionMargin = TimeSpan.FromHours(26);

    private readonly TimeZoneInfo _zone;
    private readonly TimeProvider _timeProvider;

    private StationClock(TimeZoneInfo zone, TimeProvider timeProvider)
    {
        _zone = zone;
        _timeProvider = timeProvider;
    }

    public DateTimeOffset UtcNow => _timeProvider.GetUtcNow();

    public DateOnly Today => DateOf(UtcNow);

    /// <summary>Renvoie null si le fuseau n'est pas un identifiant IANA connu.</summary>
    public static StationClock? TryCreate(string timeZoneId, TimeProvider timeProvider) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out var zone) && zone.HasIanaId
            ? new StationClock(zone, timeProvider)
            : null;

    public DateTimeOffset ToLocal(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, _zone);

    /// <summary>Date de la journée de diffusion qui contient cet instant.</summary>
    public DateOnly DateOf(DateTimeOffset instant) => DateOnly.FromDateTime(ToLocal(instant).DateTime);

    /// <summary>Dure 23, 24 ou 25 h réelles selon les changements d'heure.</summary>
    public BroadcastDay DayOf(DateOnly date) => new(
        date,
        Resolve(date, TimeOnly.MinValue).Utc,
        Resolve(date.AddDays(1), TimeOnly.MinValue).Utc);

    public ResolvedTime Resolve(DateOnly date, TimeOnly time)
    {
        var localAsUtc = new DateTimeOffset(date.ToDateTime(time), TimeSpan.Zero);
        var before = _zone.GetUtcOffset(localAsUtc - _transitionMargin);
        var after = _zone.GetUtcOffset(localAsUtc + _transitionMargin);

        // Un décalage n'est bon que s'il est encore en vigueur à l'instant qu'il donne.
        var withBefore = localAsUtc - before;
        var withAfter = localAsUtc - after;
        var beforeIsValid = _zone.GetUtcOffset(withBefore) == before;
        var afterIsValid = _zone.GetUtcOffset(withAfter) == after;

        return (beforeIsValid, afterIsValid) switch
        {
            (true, true) when withBefore != withAfter => new(withBefore, LocalTimeAdjustment.FirstOfRepeated),
            (true, _) => new(withBefore, LocalTimeAdjustment.None),
            (_, true) => new(withAfter, LocalTimeAdjustment.None),
            _ => new(FindTransition(withAfter, withBefore, before), LocalTimeAdjustment.ShiftedAfterGap),
        };
    }

    /// <summary>Premier instant où le décalage n'est plus <paramref name="before"/>.</summary>
    private DateTimeOffset FindTransition(DateTimeOffset low, DateTimeOffset high, TimeSpan before)
    {
        while (high.Ticks - low.Ticks > 1)
        {
            var middle = low.AddTicks((high.Ticks - low.Ticks) / 2);
            if (_zone.GetUtcOffset(middle) == before)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }

        return high;
    }
}
