using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Plays;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Plays;

/// <summary>
/// Relève le nombre de connectés toutes les 30 s. L'historique d'AzuraCast ne suffit pas pendant un direct : une de
/// ses lignes peut durer des heures, et compte alors tous les auditeurs de la période.
/// </summary>
public sealed class ListenerSampler(
    PortalDbContext db, IAzuraCastClient azuraCast, TimeProvider timeProvider) : IJobHandler
{
    public const string Type = "listeners.sample";

    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        if (await db.FirstStationIdAsync(cancellationToken) is not { } stationId)
        {
            return;
        }

        NowPlaying playing;
        try
        {
            playing = await azuraCast.GetNowPlayingAsync(cancellationToken);
        }
        catch (AzuraCastException)
        {
            return; // Pas de relevé : la valeur restera « non disponible », jamais supposée.
        }

        if (!playing.IsOnline)
        {
            return;
        }

        var now = timeProvider.GetUtcNow();
        var openGaps = await db.ArchiveGaps.AsNoTracking()
            .Where(g => g.StationId == stationId && g.EndedAt == null)
            .Select(g => new RecorderGap(g.StartedAt, g.EndedAt, g.Cause))
            .ToListAsync(cancellationToken);
        db.ListenerSamples.Add(new()
        {
            StationId = stationId,
            At = now,
            Listeners = playing.Listeners.Current,
            IsLive = playing.Live.IsLive,
            IsRecorderListening = AdProofRules.IsRecorderListening(openGaps, now, now),
        });
        await db.SaveChangesAsync(cancellationToken);
    }
}
