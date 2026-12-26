using AzuraPortail.Core.Schedules;
using AzuraPortail.Core.Time;

namespace AzuraPortail.Core.Planning;

/// <summary>Un passage d'une émission de la grille publiée que ses animateurs doivent tenir. Rien n'est stocké.</summary>
/// <param name="SlotKey">Pour une exception qui remplace un créneau, la clé de celui-ci.</param>
public sealed record Shift(
    Guid ShowId,
    DateOnly Date,
    Guid SlotKey,
    string Kind,
    TimeOnly Time,
    int DurationMinutes,
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc);

public static class PlanningRules
{
    /// <summary>Jours à venir sur lesquels un remplacement peut être demandé.</summary>
    public const int ShiftHorizonDays = 60;

    public const int MaxAbsenceDays = 366;
    public const int MaxAvailabilities = 30;

    public const int BookingStepMinutes = 15;
    public const int MaxBookingMinutes = 4 * 60;
    public const int BookingHorizonDays = 60;
    public const int MaxReasonLength = 200;

    public const int RetentionMonths = 12;

    /// <summary>Rappel d'une demande sans approbation, avant le créneau.</summary>
    public static readonly TimeSpan ReminderLead = TimeSpan.FromHours(72);

    /// <summary>Une demande faite tard n'est pas rappelée dans la foulée.</summary>
    public static readonly TimeSpan ReminderGrace = TimeSpan.FromHours(24);

    /// <summary>Créneaux à tenir qui commencent entre ces deux dates incluses, dans l'ordre.</summary>
    public static IReadOnlyList<Shift> Shifts(
        ScheduleContent content, StationClock clock, DateOnly first, DateOnly last) =>
    [
        .. ScheduleRules.Airings(content, clock, first, last)
            .Where(a => a.Planned.ShowId is not null && a.Planned.Kind != ScheduleKind.Music
                && a.Planned.Date >= first && a.Planned.Date <= last)
            .Select(a => new Shift(
                a.Planned.ShowId!.Value, a.Planned.Date, SlotKeyOf(content, a.Planned), a.Planned.Kind,
                a.Planned.Time, a.Planned.DurationMinutes, a.StartUtc, a.EndUtc)),
    ];

    public static bool IsReminderDue(DateTimeOffset createdAt, DateTimeOffset start, DateTimeOffset now) =>
        now < start && now >= start - ReminderLead && now >= createdAt + ReminderGrace;

    public static bool IsValidAvailability(IReadOnlyList<DayOfWeek> days, TimeOnly from, TimeOnly to) =>
        days.Count > 0 && days.All(Enum.IsDefined) && days.Distinct().Count() == days.Count
        && EndMinute(to) > Minute(from);

    /// <summary>La plage couvre tout le créneau. Un créneau qui passe minuit n'est jamais couvert.</summary>
    public static bool Covers(Availability availability, DateOnly date, TimeOnly time, int durationMinutes) =>
        availability.DayList().Contains(date.DayOfWeek)
        && Minute(availability.From) <= Minute(time)
        && EndMinute(availability.To) >= Minute(time) + durationMinutes;

    public static bool IsValidAbsence(DateOnly from, DateOnly to, DateOnly today) =>
        from <= to && to >= today && to.DayNumber - from.DayNumber < MaxAbsenceDays
        && from >= today.AddDays(-MaxAbsenceDays) && to <= today.AddDays(2 * MaxAbsenceDays);

    /// <summary>
    /// Instants d'une réservation saisie en heure de la station. Une fin avant le début désigne le lendemain.
    /// Début et fin sont convertis séparément, comme la grille. Nul : la saisie est refusée.
    /// </summary>
    public static (DateTimeOffset Start, DateTimeOffset End)? Booking(
        StationClock clock, DateOnly date, TimeOnly from, TimeOnly to)
    {
        if (!IsOnStep(from) || !IsOnStep(to) || from == to
            || date < clock.Today || date > clock.Today.AddDays(BookingHorizonDays))
        {
            return null;
        }

        var start = clock.Resolve(date, from).Utc;
        var end = clock.Resolve(to < from ? date.AddDays(1) : date, to).Utc;
        var minutes = (end - start).TotalMinutes;
        return minutes >= BookingStepMinutes && minutes <= MaxBookingMinutes && end > clock.UtcNow
            ? (start, end)
            : null;
    }

    /// <summary>Un direct de la grille occupe le studio. Un enregistré est déjà prêt, il n'en a pas besoin.</summary>
    public static bool FallsOnLive(
        ScheduleContent content, StationClock clock, DateTimeOffset start, DateTimeOffset end) =>
        ScheduleRules.Airings(content, clock, clock.DateOf(start), clock.DateOf(end))
            .Any(a => a.Planned.Kind == ScheduleKind.Live && a.StartUtc < end && start < a.EndUtc);

    private static Guid SlotKeyOf(ScheduleContent content, PlannedBlock block) =>
        block.IsException
            ? content.Exceptions.First(e => e.Key == block.Key).SlotKey ?? block.Key
            : block.Key;

    private static bool IsOnStep(TimeOnly time) =>
        time.Ticks % (BookingStepMinutes * TimeSpan.TicksPerMinute) == 0;

    private static int Minute(TimeOnly time) => (time.Hour * 60) + time.Minute;

    private static int EndMinute(TimeOnly time) => time == default ? ScheduleRules.DayMinutes : Minute(time);
}
