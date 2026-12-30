using AzuraPortail.Core.Plays;
using AzuraPortail.Core.Statistics;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Music;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Statistics;

public static class AirLogGapKind
{
    /// <summary>La collecte du journal n'a pas pu lire AzuraCast.</summary>
    public const string Collect = "collect";

    /// <summary>Plus de cinq minutes sans aucun passage au journal.</summary>
    public const string Silence = "silence";

    /// <summary>Direct vu par AzuraCast, sans le détail des titres par le studio.</summary>
    public const string Live = "live";
}

public sealed record AirLogGap(string Kind, DateTimeOffset Start, DateTimeOffset End);

/// <param name="Lines">Une par diffusion, dans l'ordre, heures de la station.</param>
public sealed record AirLogData(IReadOnlyList<AirLogLine> Lines, IReadOnlyList<AirLogGap> Gaps);

/// <summary>Relevé des titres diffusés (PIL-03), d'après le journal unique. Un trou est signalé, jamais comblé.</summary>
public sealed class AirLogReport(PortalDbContext db, TimeProvider timeProvider)
{
    public const int MaxDays = 366;

    public async Task<AirLogData> BuildAsync(
        Guid stationId,
        StationClock clock,
        DateOnly from,
        DateOnly to,
        bool includeDressing,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var start = clock.DayOf(from).StartUtc;
        var end = clock.DayOf(to).EndUtc;

        var tracks = await db.Tracks.AsNoTracking().Where(t => t.StationId == stationId)
            .ToListAsync(cancellationToken);
        var isDressing = await PlayHistory.DressingAsync(db, stationId, cancellationToken);

        // La veille compte : un passage commencé avant minuit couvre le début de la période.
        var heard = await PlayHistory.LoadAsync(db, stationId, start.AddDays(-1), end, tracks, cancellationToken);
        var lines = new List<AirLogLine>();
        var lives = new List<AirLogGap>();
        foreach (var (play, kind, track, declared) in heard.Where(h => h.Play.StartedAt >= start))
        {
            if (kind is HeardKind.Portal or HeardKind.Ignored)
            {
                continue;
            }

            if (kind == HeardKind.Unidentified && play is { Origin: PlayOrigin.H24, Live: true, MediaRef: null })
            {
                Add(lives, AirLogGapKind.Live, play.StartedAt, play.EndedAt);
                continue;
            }

            var dressing = track is not null && isDressing(track);
            if (dressing && !includeDressing)
            {
                continue;
            }

            TimeSpan? duration = declared && track is null && play.EndedAt == play.StartedAt ? null : play.EndedAt - play.StartedAt;
            lines.Add(new()
            {
                Start = clock.ToLocal(play.StartedAt),
                End = duration is null ? null : clock.ToLocal(play.EndedAt),
                Title = track?.Title ?? play.Title ?? string.Empty,
                Artist = track?.Artist ?? play.Artist ?? string.Empty,
                Composer = track?.Composer ?? string.Empty,
                Album = track?.Album ?? string.Empty,
                Genre = track?.Genre ?? string.Empty,
                Isrc = track is { Isrc.Length: > 0 } ? track.Isrc : play.Isrc ?? string.Empty,
                Label = track?.Label ?? string.Empty,
                Duration = duration,
                TrackLength = track is null ? null : TimeSpan.FromMilliseconds(track.LengthMs),
                Live = play.Live || play.Origin == PlayOrigin.Studio,
                Cut = track is not null && AirLogRules.IsCut(duration!.Value, track.AiredMs),
                Dressing = dressing,
                Declared = declared,
                TrackId = track?.Id,
            });
        }

        var gaps = await CollectGapsAsync(stationId, start, end < now ? end : now, cancellationToken);
        gaps.AddRange(Silences(heard.Select(h => h.Play), start, end < now ? end : now));
        gaps.AddRange(lives);
        return new(lines, [.. gaps.OrderBy(g => g.Start).Select(g =>
            g with { Start = clock.ToLocal(g.Start), End = clock.ToLocal(g.End) })]);
    }

    /// <summary>Deux morceaux jointifs ne font qu'un.</summary>
    private static void Add(List<AirLogGap> gaps, string kind, DateTimeOffset start, DateTimeOffset end)
    {
        if (gaps.Count > 0 && start - gaps[^1].End <= TimeSpan.FromSeconds(5))
        {
            gaps[^1] = gaps[^1] with { End = end };
        }
        else
        {
            gaps.Add(new(kind, start, end));
        }
    }

    private async Task<List<AirLogGap>> CollectGapsAsync(
        Guid stationId, DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken)
    {
        var gaps = await db.PlayGaps.AsNoTracking()
            .Where(g => g.StationId == stationId && g.Status != PlayGapStatus.Filled
                && g.StartedAt < end && (g.EndedAt == null || g.EndedAt > start))
            .ToListAsync(cancellationToken);
        return [.. gaps.Select(g => new AirLogGap(
            AirLogGapKind.Collect,
            g.StartedAt > start ? g.StartedAt : start,
            g.EndedAt is { } ended && ended < end ? ended : end))];
    }

    /// <param name="plays">Triés par début, tous passages compris : chroniques et écrans couvrent aussi l'antenne.</param>
    private static IEnumerable<AirLogGap> Silences(
        IEnumerable<Play> plays, DateTimeOffset start, DateTimeOffset end)
    {
        var covered = start;
        foreach (var play in plays)
        {
            if (play.StartedAt >= end)
            {
                break;
            }

            if (play.StartedAt - covered > AirLogRules.SilenceThreshold)
            {
                yield return new(AirLogGapKind.Silence, covered, play.StartedAt);
            }

            if (play.EndedAt > covered)
            {
                covered = play.EndedAt;
            }
        }

        if (end - covered > AirLogRules.SilenceThreshold)
        {
            yield return new(AirLogGapKind.Silence, covered, end);
        }
    }
}
