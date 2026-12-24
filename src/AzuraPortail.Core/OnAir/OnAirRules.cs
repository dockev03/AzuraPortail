using AzuraPortail.Core.Schedules;
using AzuraPortail.Core.Time;

namespace AzuraPortail.Core.OnAir;

public static class UpcomingSource
{
    /// <summary>File de l'AutoDJ : ce qu'AzuraCast a déjà choisi.</summary>
    public const string Queue = "queue";

    /// <summary>Élément du plan pas encore en file : prévu, rien n'est prouvé.</summary>
    public const string Planned = "planned";
}

public sealed record Upcoming(
    string Source, DateTimeOffset At, string? Title, string? Artist, string? Kind, string? Show, Guid? PlanItemId);

/// <summary>Règles de la vue « à l'antenne » (GRI-03).</summary>
public static class OnAirRules
{
    public const int MaxUpcoming = 10;

    /// <summary>Au-delà, une donnée est ancienne et jamais présentée comme actuelle.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(60);

    public static bool IsStale(DateTimeOffset asOf, DateTimeOffset now) => now - asOf > StaleAfter;

    /// <summary>
    /// Instant dont date réellement le titre en cours : AzuraCast peut répondre avec un titre déjà terminé.
    /// Durée inconnue ou direct : l'heure de la lecture fait foi.
    /// </summary>
    public static DateTimeOffset TrackAsOf(
        DateTimeOffset readAt, DateTimeOffset startedAt, int durationSeconds, bool isLive)
    {
        var end = startedAt.AddSeconds(durationSeconds);
        return isLive || durationSeconds <= 0 || end >= readAt ? readAt : end;
    }

    /// <summary>Bloc de la grille qui couvre cet instant, ou nul dans un trou.</summary>
    public static AiringBlock? ProgrammeAt(ScheduleContent content, StationClock clock, DateTimeOffset instant)
    {
        var date = DateOnly.FromDateTime(clock.ToLocal(instant).DateTime);
        // La veille compte : un bloc peut passer minuit.
        return ScheduleRules.Airings(content, clock, date.AddDays(-1), date)
            .Where(b => b.StartUtc <= instant && instant < b.EndUtc)
            .OrderByDescending(b => b.StartUtc)
            .FirstOrDefault();
    }

    /// <summary>
    /// La file, puis les éléments du plan qu'elle ne contient pas encore, dans l'ordre des heures. Un élément
    /// n'apparaît qu'une fois et aucun titre n'est inventé.
    /// </summary>
    public static IReadOnlyList<Upcoming> Merge(IEnumerable<Upcoming> queue, IEnumerable<Upcoming> planned)
    {
        var queued = queue.ToList();
        var ids = queued.Select(u => u.PlanItemId).OfType<Guid>().ToHashSet();
        return
        [
            .. queued.Concat(planned.Where(u => u.PlanItemId is not { } id || !ids.Contains(id)))
                .OrderBy(u => u.At)
                .Take(MaxUpcoming),
        ];
    }
}
