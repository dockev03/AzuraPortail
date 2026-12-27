using AzuraPortail.Core;
using AzuraPortail.Core.Statistics;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Archive;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AzuraPortail.Infrastructure.Statistics;

/// <summary>
/// Archive l'audience des périodes terminées (PIL-06), avant qu'AzuraCast ne l'efface : toute la station, puis chaque
/// émission et chaque chronique, par jour, semaine et mois. Une période n'est écrite qu'une fois. AzuraCast muet :
/// rien n'est écrit, le passage suivant reprend.
/// </summary>
public sealed partial class ListenerStatsCollector(
    PortalDbContext db,
    IAzuraCastPluginClient plugin,
    AudienceReport audience,
    ArchiveAccess schedule,
    TimeProvider timeProvider,
    ILogger<ListenerStatsCollector> logger) : IJobHandler
{
    public const string Type = "listeners.archive";

    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    /// <summary>AzuraCast sans limite de conservation : la première collecte ne remonte pas plus loin.</summary>
    public const int MaxDays = 366;

    /// <summary>Appels par passage : la première collecte s'étale sans charger AzuraCast.</summary>
    public const int MaxCalls = 300;

    /// <summary>Les dernières écoutes sont écrites avec un peu de retard.</summary>
    private static readonly TimeSpan _settled = TimeSpan.FromMinutes(10);

    /// <summary>Un passage joué par le studio hors ligne n'est prouvé qu'à son retour.</summary>
    private static readonly TimeSpan _playsSettled = TimeSpan.FromDays(2);

    private sealed record Target(Guid? ShowId, string Span, DateOnly StartsOn, IReadOnlyList<StatWindow> Windows);

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        var station = await db.Stations.AsNoTracking().OrderBy(s => s.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (station is null || StationClock.TryCreate(station.TimeZone, timeProvider) is not { } clock)
        {
            return;
        }

        try
        {
            await CollectAsync(station.Id, clock, cancellationToken);
        }
        catch (AzuraCastException exception)
        {
            // Pas d'échec du travail : la période reste à prendre, la supervision signale la panne.
            LogUnavailable(exception.Code);
        }
    }

    private async Task CollectAsync(Guid stationId, StationClock clock, CancellationToken cancellationToken)
    {
        if ((await plugin.GetHealthAsync(cancellationToken)).Audience is not { Level: PluginAudienceSettings.All } settings)
        {
            LogUnavailable("audience_disabled");
            return;
        }

        var known = (await db.ListenerStatPeriods.AsNoTracking()
                .Where(p => p.StationId == stationId)
                .Select(p => new { p.ShowId, p.Span, p.StartsOn })
                .ToListAsync(cancellationToken))
            .Select(p => (p.ShowId, p.Span, p.StartsOn))
            .ToHashSet();
        var kept = ListenerStatRules.FirstKept(clock, settings.KeepDays, MaxDays);
        if (await FirstDayAsync(clock, known, kept, cancellationToken) is not { } first)
        {
            return;
        }

        var targets = new List<Target>();
        var end = clock.UtcNow - _settled;
        foreach (var (span, startsOn, start, stop) in Periods(clock, first, end))
        {
            if (known.Contains((null, span, startsOn)))
            {
                continue;
            }

            if (startsOn < kept)
            {
                db.ListenerStatPeriods.Add(Missing(
                    stationId, new(null, span, startsOn, [new(start, stop)]), StatCause.Expired, 0));
                continue;
            }

            targets.Add(new(null, span, startsOn, [new(start, stop)]));
        }

        await db.SaveChangesAsync(cancellationToken);
        targets.AddRange(await ShowTargetsAsync(clock, first, kept, end, known, cancellationToken));
        if (targets.Count == 0)
        {
            return;
        }

        targets = [.. targets.Take(MaxCalls)];
        var points = await audience.PointsAsync(
            targets.Min(t => t.Windows[0].From).AddMinutes(-1),
            targets.Max(t => t.Windows[^1].To).AddMinutes(1),
            cancellationToken);
        foreach (var target in targets)
        {
            var result = await plugin.GetAudienceAsync(
                [.. target.Windows.Select(w => new AudienceWindow(w.From, w.To))], cancellationToken);
            var coverage = ListenerStatRules.Coverage(points, target.Windows);
            var doubt = ListenerStatRules.Doubt(
                points,
                target.Windows,
                result.Since,
                result.Totals.Connections + result.Bots.Connections,
                coverage);
            db.ListenerStatPeriods.Add(doubt is null
                ? Collected(stationId, target, result, coverage)
                : Missing(stationId, target, doubt, coverage));

            // Une par une : une panne au milieu garde ce qui est fait.
            await db.SaveChangesAsync(cancellationToken);
            db.ChangeTracker.Clear();
        }
    }

    /// <summary>
    /// Début de l'historique : la plus ancienne période archivée, sinon la première écoute d'AzuraCast. Avant, il n'y a
    /// pas de trou à signaler : la station n'existait peut-être pas.
    /// </summary>
    private async Task<DateOnly?> FirstDayAsync(
        StationClock clock,
        IReadOnlySet<(Guid? ShowId, string Span, DateOnly StartsOn)> known,
        DateOnly kept,
        CancellationToken cancellationToken)
    {
        var days = known.Where(p => p is { ShowId: null, Span: StatSpan.Day }).Select(p => p.StartsOn).ToList();
        if (days.Count > 0)
        {
            return days.Min();
        }

        var yesterday = clock.DayOf(clock.Today.AddDays(-1));
        var probe = await plugin.GetAudienceAsync([new(yesterday.StartUtc, yesterday.EndUtc)], cancellationToken);
        return probe.Since is not { } since ? null
            : clock.DateOf(since) is var date && date > kept ? date
            : kept;
    }

    /// <summary>Périodes finies qui touchent l'historique, les plus anciennes d'abord : elles expirent en premier.</summary>
    private static IEnumerable<(string Span, DateOnly StartsOn, DateTimeOffset Start, DateTimeOffset End)> Periods(
        StationClock clock, DateOnly first, DateTimeOffset until)
    {
        return StatSpan.All.SelectMany(Of).OrderBy(p => p.Item2);

        IEnumerable<(string, DateOnly, DateTimeOffset, DateTimeOffset)> Of(string span)
        {
            for (var date = StatSpan.StartOf(span, first); ; date = StatSpan.Next(span, date))
            {
                var end = clock.DayOf(StatSpan.Next(span, date)).StartUtc;
                if (end > until)
                {
                    yield break;
                }

                yield return (span, date, clock.DayOf(date).StartUtc, end);
            }
        }
    }

    private async Task<IReadOnlyList<Target>> ShowTargetsAsync(
        StationClock clock,
        DateOnly first,
        DateOnly kept,
        DateTimeOffset end,
        IReadOnlySet<(Guid? ShowId, string Span, DateOnly StartsOn)> known,
        CancellationToken cancellationToken)
    {
        var start = clock.DayOf(kept).StartUtc;
        if (end <= start)
        {
            return [];
        }

        var kinds = await db.Shows.AsNoTracking().IgnoreQueryFilters()
            .ToDictionaryAsync(s => s.Id, s => s.Kind, cancellationToken);

        // Une émission se mesure sur ses créneaux publiés, une chronique sur ses passages prouvés.
        var blocks = (await schedule.BlocksAsync(clock, new(start, end), cancellationToken))
            .Where(b => b.ShowId is { } show && kinds.GetValueOrDefault(show) == ShowKind.Program)
            .Select(b => (Show: b.ShowId!.Value, Window: new StatWindow(b.Span.Start, b.Span.End)));
        var plays = (await db.Segments.AsNoTracking()
                .Where(s => s.PlayoutItemId != null)
                .Join(
                    db.Plays.Where(p => p.StartedAt < end && p.EndedAt > start),
                    s => s.PlayoutItemId,
                    p => p.PlanItemId,
                    (s, p) => new { s.ShowId, p.StartedAt, p.EndedAt })
                .ToListAsync(cancellationToken))
            .Where(p => kinds.GetValueOrDefault(p.ShowId) == ShowKind.Segment)
            .Select(p => (Show: p.ShowId, Window: new StatWindow(p.StartedAt, p.EndedAt)));

        var targets = new List<Target>();
        foreach (var show in blocks.Concat(plays).GroupBy(b => b.Show, b => b.Window))
        {
            var windows = show.ToList();
            var until = kinds[show.Key] == ShowKind.Segment ? clock.UtcNow - _playsSettled : end;
            foreach (var (span, startsOn, from, to) in Periods(clock, first > kept ? first : kept, until))
            {
                if (startsOn < kept || known.Contains((show.Key, span, startsOn))
                    || ListenerStatRules.Clip(windows, from, to) is not { Count: > 0 } aired)
                {
                    continue;
                }

                if (aired.Count > AzuraCastPluginClient.MaxWindows)
                {
                    LogTooMany(show.Key, span, startsOn, aired.Count);
                    continue;
                }

                targets.Add(new(show.Key, span, startsOn, aired));
            }
        }

        return [.. targets.OrderBy(t => t.StartsOn)];
    }

    private static ListenerStatPeriod Missing(Guid stationId, Target target, string cause, double coverage) => new()
    {
        StationId = stationId,
        ShowId = target.ShowId,
        Span = target.Span,
        StartsOn = target.StartsOn,
        Status = StatStatus.Missing,
        Cause = cause,
        Coverage = coverage,
        AirSeconds = AirSeconds(target),
    };

    private static ListenerStatPeriod Collected(
        Guid stationId, Target target, PluginAudience result, double coverage) => new()
        {
            StationId = stationId,
            ShowId = target.ShowId,
            Span = target.Span,
            StartsOn = target.StartsOn,
            Status = StatStatus.Collected,
            Coverage = coverage,
            AirSeconds = AirSeconds(target),
            Listeners = result.Totals.Listeners,
            Connections = result.Totals.Connections,
            ListenSeconds = result.Totals.Seconds,
            BotListeners = result.Bots.Listeners,
            BotConnections = result.Bots.Connections,
            BotSeconds = result.Bots.Seconds,
            Lines =
            [
                .. result.Breakdown.Select(line => new ListenerStatLine
                {
                    StationId = stationId,
                    Dimension = line.Dimension,
                    Country = line.Country,
                    Region = line.Region,
                    Value = line.Value.Length > ListenerStatLine.MaxValueLength
                        ? line.Value[..ListenerStatLine.MaxValueLength]
                        : line.Value,
                    Listeners = line.Listeners,
                    Connections = line.Connections,
                    ListenSeconds = line.Seconds,
                }),
            ],
        };

    private static long AirSeconds(Target target) => target.Windows.Sum(w => (long)(w.To - w.From).TotalSeconds);

    [LoggerMessage(LogLevel.Warning, "Archivage de l'audience impossible : {Code}.")]
    private partial void LogUnavailable(string code);

    [LoggerMessage(LogLevel.Warning, "Audience non archivée, trop de passages : {ShowId}, {Span} du {StartsOn} ({Count}).")]
    private partial void LogTooMany(Guid showId, string span, DateOnly startsOn, int count);
}
