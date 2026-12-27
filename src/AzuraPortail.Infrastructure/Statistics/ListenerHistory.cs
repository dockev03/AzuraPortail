using AzuraPortail.Core;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Statistics;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Statistics;

/// <param name="ListenSeconds">Durée d'écoute cumulée.</param>
public sealed record HistoryCounts(int Listeners, int Connections, long ListenSeconds);

/// <param name="Cause">Pourquoi il n'y a pas de chiffre ; nul pour une période relevée.</param>
/// <param name="Coverage">Part confirmée par les relevés du portail, de 0 à 1 ; nulle si rien n'est archivé.</param>
/// <param name="Audience">Robots exclus. Nul : un trou n'est jamais un zéro.</param>
public sealed record HistoryFigures(
    DateOnly StartsOn,
    DateOnly EndsOn,
    string Status,
    string? Cause,
    double? Coverage,
    long? AirSeconds,
    HistoryCounts? Audience,
    HistoryCounts? Bots);

/// <param name="Value">Vide : inconnu d'AzuraCast.</param>
public sealed record HistoryLine(string? Country, string? Region, string Value, HistoryCounts Counts);

/// <summary>Écart à l'année d'avant, seulement si les deux périodes sont relevées.</summary>
public sealed record HistoryDelta(int Listeners, int Connections, long ListenSeconds);

/// <param name="Breakdown">Nul : non demandée, ou période sans chiffre.</param>
public sealed record HistoryPeriod(
    HistoryFigures Figures,
    HistoryFigures? YearBefore,
    HistoryDelta? Delta,
    IReadOnlyList<HistoryLine>? Breakdown);

/// <summary>
/// Moyennes par jour relevé. Aucun total : ni les auditeurs uniques ni les écoutes à cheval sur minuit ne
/// s'additionnent d'un jour à l'autre.
/// </summary>
/// <param name="Days">Jours relevés, sur <paramref name="CalendarDays"/> jours du calendrier.</param>
/// <param name="Coverage">Part confirmée, en moyenne sur les jours relevés.</param>
public sealed record HistoryAverage(
    int Days,
    int CalendarDays,
    double? Coverage,
    double? Listeners,
    double? Connections,
    double? ListenSeconds);

public sealed record HistoryData(
    Guid? ShowId,
    string? ShowName,
    string Span,
    string? Breakdown,
    IReadOnlyList<HistoryPeriod> Periods,
    HistoryAverage DailyAverage,
    HistoryAverage? YearBeforeDailyAverage);

public sealed record HistoryScope(Guid Id, string Name, string Kind);

/// <summary>Historique d'audience archivé (PIL-06, ADR-63). L'appelant a contrôlé le droit sur la portée.</summary>
public sealed class ListenerHistory(PortalDbContext db)
{
    /// <summary>La collecte passe chaque heure : avant ce délai, son absence ne dit rien.</summary>
    private static readonly TimeSpan _collected = TimeSpan.FromHours(2);

    /// <summary>Émissions et chroniques qui ont un historique, supprimées comprises.</summary>
    public async Task<IReadOnlyList<HistoryScope>> ScopesAsync(
        EffectiveRights rights, CancellationToken cancellationToken)
    {
        var shows = await db.Shows.AsNoTracking().IgnoreQueryFilters()
            .Where(s => db.ListenerStatPeriods.Any(p => p.ShowId == s.Id))
            .OrderBy(s => s.Name)
            .Select(s => new HistoryScope(s.Id, s.Name, s.Kind))
            .ToListAsync(cancellationToken);
        return [.. shows.Where(s => rights.Allows(PortalAction.Statistics, AccessLevel.Read, s.Id))];
    }

    /// <param name="starts">Premiers jours des périodes, dans l'ordre, au moins une.</param>
    /// <returns>Nul : émission inconnue.</returns>
    public async Task<HistoryData?> BuildAsync(
        Guid stationId,
        StationClock clock,
        Guid? showId,
        string span,
        IReadOnlyList<DateOnly> starts,
        string? breakdown,
        bool compare,
        CancellationToken cancellationToken)
    {
        var show = showId is null ? null : await db.Shows.AsNoTracking().IgnoreQueryFilters()
            .Where(s => s.Id == showId && s.StationId == stationId)
            .Select(s => new HistoryScope(s.Id, s.Name, s.Kind))
            .SingleOrDefaultAsync(cancellationToken);
        if (showId is not null && show is null)
        {
            return null;
        }

        var (oldest, newest) = (compare ? StatSpan.YearBefore(span, starts[0]) : starts[0], starts[^1]);
        var periods = db.ListenerStatPeriods.AsNoTracking().Where(p => p.StationId == stationId);
        var spanning = periods.Where(p => p.Span == span && p.StartsOn >= oldest && p.StartsOn <= newest);
        var rows = await spanning.Where(p => p.ShowId == showId)
            .ToDictionaryAsync(p => p.StartsOn, cancellationToken);

        // La station a une ligne pour chaque période collectée, trou compris : elle explique l'absence d'une émission.
        var station = showId is null
            ? rows.ToDictionary(r => r.Key, r => r.Value.Cause)
            : await spanning.Where(p => p.ShowId == null)
                .ToDictionaryAsync(p => p.StartsOn, p => p.Cause, cancellationToken);
        var firstDay = await periods.Where(p => p.ShowId == null && p.Span == StatSpan.Day)
            .MinAsync(p => (DateOnly?)p.StartsOn, cancellationToken);
        var settled = _collected
            + (show?.Kind == ShowKind.Segment ? ListenerStatsCollector.PlaysSettled : TimeSpan.Zero);

        var lines = breakdown is null
            ? null
            : await LinesAsync([.. starts.Where(rows.ContainsKey).Select(s => rows[s].Id)], breakdown, cancellationToken);

        // Seules les périodes finies entrent dans la moyenne : un mois entamé fausserait la comparaison.
        var finished = starts.Where(s => StatSpan.Next(span, s) <= clock.Today).ToList();
        var before = compare ? finished.ConvertAll(s => StatSpan.YearBefore(span, s)) : [];
        return new(
            showId,
            show?.Name,
            span,
            breakdown,
            [.. starts.Select(Period)],
            await AverageAsync(finished),
            compare ? await AverageAsync(before) : null);

        HistoryPeriod Period(DateOnly start)
        {
            var figures = Figures(start);
            var yearBefore = compare ? Figures(StatSpan.YearBefore(span, start)) : null;
            return new(
                figures,
                yearBefore,
                figures.Audience is { } now && yearBefore?.Audience is { } then
                    ? new(
                        now.Listeners - then.Listeners,
                        now.Connections - then.Connections,
                        now.ListenSeconds - then.ListenSeconds)
                    : null,
                lines is not null && figures.Audience is not null ? [.. lines[rows[start].Id]] : null);
        }

        HistoryFigures Figures(DateOnly start)
        {
            var end = StatSpan.Next(span, start);
            if (!rows.TryGetValue(start, out var row))
            {
                var isKnown = station.TryGetValue(start, out var cause);
                return new(
                    start,
                    end.AddDays(-1),
                    StatStatus.Missing,
                    ListenerStatRules.Absence(
                        isCollected: isKnown,
                        stationCause: cause,
                        isInHistory: firstDay < end,
                        isSettled: clock.DayOf(end).StartUtc + settled <= clock.UtcNow),
                    null,
                    null,
                    null,
                    null);
            }

            return new(
                start,
                end.AddDays(-1),
                row.Status,
                row.Cause,
                row.Coverage,
                row.AirSeconds,
                Counts(row.Listeners, row.Connections, row.ListenSeconds),
                Counts(row.BotListeners, row.BotConnections, row.BotSeconds));
        }

        async Task<HistoryAverage> AverageAsync(IReadOnlyList<DateOnly> of)
        {
            if (of.Count == 0)
            {
                return new(0, 0, null, null, null, null);
            }

            var (from, to) = (of[0], StatSpan.Next(span, of[^1]));
            var days = await periods
                .Where(p => p.ShowId == showId && p.Span == StatSpan.Day && p.Status == StatStatus.Collected
                    && p.StartsOn >= from && p.StartsOn < to)
                .Select(p => new { p.Coverage, p.Listeners, p.Connections, p.ListenSeconds })
                .ToListAsync(cancellationToken);
            var calendar = to.DayNumber - from.DayNumber;
            return days.Count == 0
                ? new(0, calendar, null, null, null, null)
                : new(
                    days.Count,
                    calendar,
                    days.Average(d => d.Coverage),
                    days.Average(d => d.Listeners),
                    days.Average(d => d.Connections),
                    days.Average(d => d.ListenSeconds));
        }
    }

    private static HistoryCounts? Counts(int? listeners, int? connections, long? seconds) =>
        listeners is { } people && connections is { } plays && seconds is { } time ? new(people, plays, time) : null;

    private async Task<ILookup<Guid, HistoryLine>> LinesAsync(
        Guid[] periods, string dimension, CancellationToken cancellationToken) =>
        (await db.Set<ListenerStatLine>().AsNoTracking()
            .Where(l => l.Dimension == dimension && periods.Contains(l.PeriodId))
            .OrderByDescending(l => l.Listeners).ThenBy(l => l.Value).ThenBy(l => l.Country).ThenBy(l => l.Region)
            .ToListAsync(cancellationToken))
        .ToLookup(l => l.PeriodId, l => new HistoryLine(
            l.Country, l.Region, l.Value, new(l.Listeners, l.Connections, l.ListenSeconds)));
}
