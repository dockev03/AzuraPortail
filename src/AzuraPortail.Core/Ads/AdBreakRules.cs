using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Time;

namespace AzuraPortail.Core.Ads;

/// <summary>Jours et heures locales, fin exclue (00:00 : minuit).</summary>
public readonly record struct DayWindow(int Days, TimeOnly Start, TimeOnly End)
{
    /// <summary>Vrai si l'heure locale tombe dans la plage.</summary>
    public bool Contains(DateTimeOffset local) =>
        Covers(local.DayOfWeek, TimeOnly.FromTimeSpan(local.TimeOfDay));

    public bool Covers(DayOfWeek day, TimeOnly time) =>
        (Days & (1 << (int)day)) != 0 && time >= Start && (End == TimeOnly.MinValue || time < End);
}

/// <summary>Ce que le calcul de capacité lit d'un écran. <paramref name="SpotRoom"/> : hors jingles.</summary>
public sealed record AdScreen(int Days, TimeOnly Time, TimeSpan Tolerance, TimeSpan Maximum, TimeSpan SpotRoom);

public static class AdBreakRules
{
    public const int MaxNameLength = 200;
    public const int MinSeconds = 10;
    public const int MaxSeconds = 1800;
    public const int MaxToleranceMinutes = 60;
    public const int MaxTemplates = 500;
    public const int MaxForbiddenWindows = 20;
    public const int MaxMentionLength = 300;

    /// <summary>Durée supposée d'un spot tant que la campagne n'en a pas.</summary>
    public static readonly TimeSpan AssumedSpot = TimeSpan.FromSeconds(30);

    private const int EveryDay = 0b111_1111;
    private const int MinutesPerDay = 24 * 60;
    private const int MinutesPerWeek = 7 * MinutesPerDay;

    public static bool IsValid(int days, TimeOnly time, string mode, int toleranceMinutes, int maxSeconds) =>
        days is > 0 and <= EveryDay
        && time.Ticks % TimeSpan.TicksPerMinute == 0
        && mode is PlayoutMode.Soft or PlayoutMode.Strict
        && toleranceMinutes <= MaxToleranceMinutes
        // Une heure stricte sans fenêtre ne serait jamais tenue (ADR-26).
        && toleranceMinutes >= (mode == PlayoutMode.Strict ? 1 : 0)
        && maxSeconds is >= MinSeconds and <= MaxSeconds;

    /// <summary>Deux écrans dont les diffusions prévues se chevauchent, semaine bouclée comprise.</summary>
    public static bool Overlap(int days, TimeOnly time, int maxSeconds, int otherDays, TimeOnly otherTime, int otherMaxSeconds)
    {
        foreach (var a in Starts(days, time))
        {
            foreach (var b in Starts(otherDays, otherTime))
            {
                // Écart de a vers b, puis de b vers a : l'un des deux est plus court que l'écran qui précède.
                if (Wrap(b - a) * 60 < maxSeconds || Wrap(a - b) * 60 < otherMaxSeconds)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Vrai si une partie de [<paramref name="from"/>, <paramref name="to"/>[ tombe dans une plage interdite, à
    /// l'heure réelle de la station. Parcours minute par minute : les heures sautées ou répétées sont justes d'office.
    /// </summary>
    public static bool IsForbidden(
        IReadOnlyList<DayWindow> forbidden, DateTimeOffset from, DateTimeOffset to, StationClock clock)
    {
        if (forbidden.Count == 0)
        {
            return false;
        }

        for (var instant = from; instant < to; instant += TimeSpan.FromMinutes(1))
        {
            var local = clock.ToLocal(instant);
            if (forbidden.Any(window => window.Contains(local)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Heure la plus tôt où avancer un écran : autant que sa tolérance de retard, le même jour à la station, sans
    /// entrer dans une plage interdite.
    /// </summary>
    public static DateTimeOffset EarliestAt(
        IReadOnlyList<DayWindow> forbidden, DateTimeOffset due, DateTimeOffset windowEnd, StationClock clock)
    {
        var earliest = due;
        while (earliest > due - (windowEnd - due))
        {
            var before = earliest.AddMinutes(-1);
            if (clock.DateOf(before) != clock.DateOf(due) || IsForbidden(forbidden, before, earliest, clock))
            {
                break;
            }

            earliest = before;
        }

        return earliest;
    }

    /// <summary>Tout le passage possible d'un écran doit être permis : retard toléré puis durée maximale.</summary>
    public static bool IsForbidden(
        IReadOnlyList<DayWindow> forbidden,
        DateTimeOffset due,
        TimeSpan tolerance,
        TimeSpan maximum,
        StationClock clock) =>
        IsForbidden(forbidden, due, due + tolerance + maximum, clock);

    /// <summary>
    /// Nombre d'écrans où la campagne peut encore passer, une fois au plus par écran. Maximum théorique : la
    /// concurrence entre campagnes relève du placement (07c).
    /// </summary>
    public static int Capacity(
        DateOnly start,
        DateOnly end,
        IReadOnlyList<DayWindow> campaign,
        IReadOnlyList<AdScreen> screens,
        IReadOnlyList<DayWindow> forbidden,
        TimeSpan spot,
        StationClock clock)
    {
        var now = clock.UtcNow;
        var count = 0;
        var first = start > clock.Today ? start : clock.Today;
        for (var date = first; date <= end; date = date.AddDays(1))
        {
            var day = 1 << (int)date.DayOfWeek;
            foreach (var screen in screens)
            {
                if ((screen.Days & day) == 0 || spot > screen.SpotRoom
                    || !campaign.Any(w => w.Covers(date.DayOfWeek, screen.Time)))
                {
                    continue;
                }

                var due = clock.Resolve(date, screen.Time).Utc;
                if (due > now && !IsForbidden(forbidden, due, screen.Tolerance, screen.Maximum, clock))
                {
                    count++;
                }
            }
        }

        return count;
    }

    private static IEnumerable<int> Starts(int days, TimeOnly time) =>
        Enumerable.Range(0, 7).Where(day => (days & (1 << day)) != 0)
            .Select(day => (day * MinutesPerDay) + (time.Hour * 60) + time.Minute);

    private static int Wrap(int minutes) => ((minutes % MinutesPerWeek) + MinutesPerWeek) % MinutesPerWeek;
}
