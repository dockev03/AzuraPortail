namespace AzuraPortail.Core.Music;

/// <summary>
/// Tranche où la part francophone est suivie (MUS-05), en heure de la station. Aucune n'est livrée : les
/// obligations de la station se saisissent.
/// </summary>
public sealed class QuotaSlot : StationEntity
{
    public const int MaxNameLength = 60;

    public const int AllDays = 0b111_1111;

    public const int MaxSlots = 20;

    public required string Name { get; set; }

    /// <summary>Un bit par jour, lundi en premier.</summary>
    public required int Days { get; set; }

    public required TimeOnly Start { get; set; }

    /// <summary>Exclue. 00:00 : minuit. Avant le début : le lendemain.</summary>
    public required TimeOnly End { get; set; }

    /// <summary>Part minimale attendue, en pourcentage.</summary>
    public required int Threshold { get; set; }

    public QuotaWindow Window => new(Days, Start, End);

    public static int IsoDay(DateOnly date) => (((int)date.DayOfWeek + 6) % 7) + 1;
}

/// <summary>Jours et heures d'une tranche. Début égal à la fin : toute la journée.</summary>
public readonly record struct QuotaWindow(int Days, TimeOnly Start, TimeOnly End)
{
    public static readonly QuotaWindow Always = new(QuotaSlot.AllDays, TimeOnly.MinValue, TimeOnly.MinValue);

    /// <summary>
    /// Jour de la tranche auquel appartient ce moment, nul s'il est hors tranche. Une tranche qui passe minuit
    /// appartient au jour où elle commence.
    /// </summary>
    public DateOnly? DayOf(DateTime local)
    {
        var time = TimeOnly.FromDateTime(local);
        var date = DateOnly.FromDateTime(local);
        if (time >= Start && (End <= Start || time < End) && On(date))
        {
            return date;
        }

        return End <= Start && time < End && On(date.AddDays(-1)) ? date.AddDays(-1) : null;
    }

    private bool On(DateOnly date) => (Days & (1 << (QuotaSlot.IsoDay(date) - 1))) != 0;

    /// <summary>Moments, par pas, des tranches qui commencent entre ces deux dates de la station.</summary>
    public IEnumerable<DateTime> Moments(DateOnly from, DateOnly to)
    {
        for (var date = from; date <= to.AddDays(1); date = date.AddDays(1))
        {
            for (var minute = 0; minute < 24 * 60; minute += Rotation.StepMinutes)
            {
                var moment = date.ToDateTime(TimeOnly.MinValue).AddMinutes(minute);
                if (DayOf(moment) is { } day && day >= from && day <= to)
                {
                    yield return moment;
                }
            }
        }
    }
}
