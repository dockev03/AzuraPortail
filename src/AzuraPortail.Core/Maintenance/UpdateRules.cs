using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Core.Time;

namespace AzuraPortail.Core.Maintenance;

public enum UpdateVerdict
{
    Allowed,

    /// <summary>AzuraCast, AntennaLive ou la session ouverte disent qu'un direct est en cours.</summary>
    Live,

    /// <summary>La grille prévoit un direct maintenant, ou d'ici <see cref="UpdateRules.Margin"/>.</summary>
    LivePlanned,

    /// <summary>AzuraCast ne répond pas : un direct est possible, rien n'est supposé.</summary>
    Unknown,
}

/// <summary>Une mise à jour arrête le portail : jamais pendant un direct ni juste avant (INS-04).</summary>
public static class UpdateRules
{
    public static readonly TimeSpan Margin = TimeSpan.FromMinutes(10);

    /// <param name="azuraCastLive">Nul : AzuraCast est configuré mais ne répond pas.</param>
    /// <param name="published">Grille publiée, ou nul s'il n'y en a pas encore.</param>
    public static UpdateVerdict Judge(
        bool? azuraCastLive,
        bool sessionOpen,
        IEnumerable<LiveSignal> signals,
        ScheduleContent? published,
        StationClock clock,
        DateTimeOffset now)
    {
        if (azuraCastLive is true || sessionOpen || signals.Any(s => s.Live && now - s.ReceivedAt < LiveSignal.MaxAge))
        {
            return UpdateVerdict.Live;
        }

        if (published is not null && IsLivePlanned(published, clock, now))
        {
            return UpdateVerdict.LivePlanned;
        }

        return azuraCastLive is null ? UpdateVerdict.Unknown : UpdateVerdict.Allowed;
    }

    private static bool IsLivePlanned(ScheduleContent content, StationClock clock, DateTimeOffset now)
    {
        // La veille compte, un bloc peut passer minuit ; la date de la fin de la marge aussi.
        var until = now + Margin;
        return ScheduleRules.Airings(content, clock, clock.DateOf(now).AddDays(-1), clock.DateOf(until))
            .Any(b => b.Planned.Kind == ScheduleKind.Live && b.StartUtc <= until && b.EndUtc > now);
    }
}
