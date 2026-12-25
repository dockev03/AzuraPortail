using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Plays;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AzuraPortail.Infrastructure.Playout;

/// <summary>
/// Bascule entre H24 et direct. Au rendu d'antenne, un nouveau plan part aussitôt : le H24 rattrape ce que le
/// studio n'a pas joué, tant que la fenêtre est ouverte.
/// </summary>
public sealed partial class LiveMonitor(
    PortalDbContext db,
    IAzuraCastClient azuraCast,
    JobQueue queue,
    TimeProvider timeProvider,
    ILogger<LiveMonitor> logger) : IJobHandler
{
    public const string Type = "live.watch";

    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);

    private static readonly TimeSpan _recorderFresh = TimeSpan.FromSeconds(30);

    /// <summary>Relève la connexion de l'animateur vue par AzuraCast.</summary>
    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        if (await db.FirstStationIdAsync(cancellationToken) is not { } stationId)
        {
            return;
        }

        NowPlaying? playing = null;
        try
        {
            playing = await azuraCast.GetNowPlayingAsync(cancellationToken);
        }
        catch (AzuraCastException exception)
        {
            LogUnavailable(exception.Code);
        }

        await UpdateAsync(stationId, LiveSource.AzuraCast, playing?.Live.IsLive, cancellationToken);
        if (playing is not null)
        {
            await SampleAsync(stationId, playing, cancellationToken);
        }
    }

    /// <summary>Le premier relevé de chaque minute est gardé : les auditeurs d'un passage en direct (PUB-09).</summary>
    private async Task SampleAsync(Guid stationId, NowPlaying playing, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var minute = new DateTimeOffset(now.UtcTicks - (now.UtcTicks % TimeSpan.TicksPerMinute), TimeSpan.Zero);
        if (await db.ListenerSamples.AnyAsync(s => s.StationId == stationId && s.At >= minute, cancellationToken))
        {
            return;
        }

        // Le fichier en cours avance à chaque enregistrement : récent, l'enregistreur est connecté au flux.
        var since = now.AddHours(-2);
        var files = await db.ArchiveHours.AsNoTracking()
            .Where(h => h.StationId == stationId && h.StartedAt >= since)
            .ToListAsync(cancellationToken);
        db.ListenerSamples.Add(new ListenerSample
        {
            StationId = stationId,
            At = now,
            Listeners = playing.Listeners.Unique,
            Live = playing.Live.IsLive,
            Recorder = files.Any(f => f.EndedAt >= now - _recorderFresh),
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Enregistre l'état d'une source (null : injoignable), puis ouvre ou ferme la session.</summary>
    public async Task UpdateAsync(Guid stationId, string source, bool? isLive, CancellationToken cancellationToken)
    {
        await using var scope = await PlayoutLock.TakeAsync(db, stationId, cancellationToken);
        var now = timeProvider.GetUtcNow();
        var signals = await db.LiveSignals.Where(s => s.StationId == stationId).ToListAsync(cancellationToken);
        if (isLive is { } live)
        {
            var signal = signals.SingleOrDefault(s => s.Source == source);
            if (signal is null)
            {
                signal = new LiveSignal { StationId = stationId, Source = source };
                db.LiveSignals.Add(signal);
                signals.Add(signal);
            }

            signal.Live = live;
            signal.ReceivedAt = now;
        }

        var session = await db.LiveSessions
            .SingleOrDefaultAsync(s => s.StationId == stationId && s.EndedAt == null, cancellationToken);
        var picked = LiveSignal.Pick(signals, now);
        if (picked is { Live: true } && session is null)
        {
            db.LiveSessions.Add(new LiveSession { StationId = stationId, StartedAt = now, Source = picked.Source });
        }
        else if (picked is { Live: false } && session is not null)
        {
            session.EndedAt = now;
            await scope.CommitChangedAsync(queue, cancellationToken);
            return;
        }

        await scope.CommitAsync(cancellationToken);
    }

    [LoggerMessage(LogLevel.Warning, "État du direct illisible dans AzuraCast : {Code}.")]
    private partial void LogUnavailable(string code);
}
