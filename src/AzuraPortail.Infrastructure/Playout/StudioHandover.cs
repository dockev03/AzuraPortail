using AzuraPortail.Core.Devices;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Plays;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AzuraPortail.Infrastructure.Playout;

/// <summary>
/// Un écran n'a qu'un détenteur, le H24 ou le studio (ADR-46). Pendant un direct annoncé par AntennaLive, les écrans
/// proches sont retirés du plugin puis confiés au studio. Muet, le studio les garde : lui seul sait s'il les a joués.
/// </summary>
public sealed partial class StudioHandover(
    PortalDbContext db,
    IAzuraCastPluginClient plugin,
    JobQueue queue,
    TimeProvider timeProvider,
    ILogger<StudioHandover> logger) : IJobHandler
{
    public const string Type = "studio.handover";

    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);

    /// <summary>Durée confiée d'avance : la coupure que le studio peut traverser sans perdre d'écran.</summary>
    public static readonly TimeSpan Ahead = TimeSpan.FromHours(4);

    /// <summary>Le studio relit le plan toutes les 15 s : plus près de l'heure, un changement peut le manquer.</summary>
    internal static readonly TimeSpan Notice = TimeSpan.FromMinutes(1);

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        if (await db.FirstStationIdAsync(cancellationToken) is not { } stationId)
        {
            return;
        }

        if (!await db.Devices.AnyAsync(
            d => d.StationId == stationId && d.Kind == DeviceKind.AntennaLive
                && d.PairedAt != null && d.RevokedAt == null,
            cancellationToken))
        {
            await GiveBackAsync(stationId, cancellationToken); // Appareil révoqué : plus personne ne les jouera.
            return;
        }

        await using var scope = await PlayoutLock.TakeAsync(db, stationId, cancellationToken);
        var now = timeProvider.GetUtcNow();
        if (!await IsStudioLiveAsync(db, stationId, now, cancellationToken))
        {
            return;
        }

        var until = now + Ahead;
        var items = await db.PlayoutItems
            .Where(i => i.StationId == stationId && i.Source == PlayoutSource.AdBreak
                && i.StudioHeldAt == null && i.StudioStartedAt == null
                && (i.Status == PlayoutStatus.Planned || i.Status == PlayoutStatus.Synced)
                && i.WindowEnd > now && i.DueAt < until
                && !db.Plays.Any(p => p.PlanItemId == i.Id))
            .OrderBy(i => i.DueAt).ThenBy(i => i.Id)
            .ToListAsync(cancellationToken);
        var hasTaken = false;
        foreach (var item in items)
        {
            try
            {
                await plugin.DeleteItemAsync(item.Id, cancellationToken);
            }
            catch (AzuraCastException exception) when (exception.Code == AzuraCastErrors.ItemStarted)
            {
                continue; // Déjà remis à Liquidsoap : il passera en H24, le studio ne doit pas le jouer.
            }
            catch (AzuraCastException exception) when (PlayoutPlan.IsAbsent(exception))
            {
            }
            catch (AzuraCastException exception)
            {
                LogNotTaken(exception.Code);
                break; // Sans certitude, l'écran reste au H24. Nouvel essai au passage suivant.
            }

            item.StudioHeldAt = now;
            hasTaken = true;
        }

        if (hasTaken)
        {
            await scope.CommitChangedAsync(queue, cancellationToken);
        }
    }

    /// <summary>
    /// Antenne rendue et journal du studio complet : ce qu'il n'a pas commencé revient au H24, tant que la fenêtre
    /// est ouverte.
    /// </summary>
    public async Task GiveBackAsync(Guid stationId, CancellationToken cancellationToken)
    {
        if (!await db.PlayoutItems.AnyAsync(
            i => i.StationId == stationId && i.StudioHeldAt != null, cancellationToken))
        {
            return;
        }

        await using var scope = await PlayoutLock.TakeAsync(db, stationId, cancellationToken);
        var now = timeProvider.GetUtcNow();
        var held = await db.PlayoutItems
            .Where(i => i.StationId == stationId && i.StudioHeldAt != null)
            .Select(i => new
            {
                Item = i,
                StartedAt = db.Plays.Where(p => p.PlanItemId == i.Id && p.Origin == PlayOrigin.Studio)
                    .Min(p => (DateTimeOffset?)p.StartedAt),
                IsLocked = db.AdBreaks.Any(b => b.PlayoutItemId == i.Id && b.LockedAt != null),
            })
            .ToListAsync(cancellationToken);
        foreach (var row in held)
        {
            row.Item.StudioHeldAt = null;
            row.Item.StudioStartedAt ??= row.StartedAt;
            if (row.IsLocked && row.Item.StudioStartedAt is null
                && row.Item.Status is (PlayoutStatus.Planned or PlayoutStatus.Synced))
            {
                // Figé avec un contenu qui n'a peut-être plus le droit de passer : il est manqué, puis rattrapé.
                row.Item.Status = PlayoutStatus.Cancelled;
                row.Item.SettledAt = now;
            }
        }

        await scope.CommitChangedAsync(queue, cancellationToken);
    }

    /// <summary>AntennaLive a donné son état il y a moins de 45 s : il lit aussi le plan.</summary>
    internal static Task<bool> HearsAsync(
        PortalDbContext db, Guid stationId, DateTimeOffset now, CancellationToken cancellationToken) =>
        Recent(db, stationId, now).AnyAsync(cancellationToken);

    internal static Task<bool> IsStudioLiveAsync(
        PortalDbContext db, Guid stationId, DateTimeOffset now, CancellationToken cancellationToken) =>
        Recent(db, stationId, now).AnyAsync(s => s.Live, cancellationToken);

    private static IQueryable<LiveSignal> Recent(PortalDbContext db, Guid stationId, DateTimeOffset now)
    {
        var since = now - LiveSignal.MaxAge;
        return db.LiveSignals.Where(
            s => s.StationId == stationId && s.Source == LiveSource.Studio && s.ReceivedAt > since);
    }

    [LoggerMessage(LogLevel.Warning, "Écrans non confiés au studio : {Code}. Nouvel essai au passage suivant.")]
    private partial void LogNotTaken(string code);
}
