using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AzuraPortail.Infrastructure.Ads;

/// <summary>
/// Met au plan les écrans des 48 h à venir (PUB-06) : un seul élément par écran, jingle, spots, jingle. N'écrit que
/// les différences. Un échec ne perd rien : le passage suivant recommence tant que la fenêtre est ouverte.
/// </summary>
public sealed partial class SendAdBreaks(
    PortalDbContext db,
    AdRuleBook rules,
    PlayoutSounds sounds,
    PlayoutPlan plan,
    TimeProvider timeProvider,
    ILogger<SendAdBreaks> logger) : IJobHandler
{
    public const string Type = "ad.send";

    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        var station = await db.Stations.AsNoTracking().OrderBy(s => s.CreatedAt).FirstOrDefaultAsync(cancellationToken);
        if (station is null || StationClock.TryCreate(station.TimeZone, timeProvider) is not { } clock)
        {
            return;
        }

        var now = clock.UtcNow;
        var until = now + PlayoutPlan.Horizon;
        var open = await db.AdBreaks
            .Where(b => b.StationId == station.Id && b.WindowEnd > now && b.DueAt < until && b.LockedAt == null
                && (b.PlayoutItemId != null || b.Placements.Any(p => p.Status == AdPlacementStatus.Planned)))
            .OrderBy(b => b.DueAt)
            .Select(b => b.Id)
            .ToListAsync(cancellationToken);
        foreach (var id in open)
        {
            db.ChangeTracker.Clear();
            try
            {
                await SendAsync(station.Id, station.Name, id, clock, cancellationToken);
            }
            catch (AzuraCastException exception)
            {
                LogNotSent(id, exception.Code);
            }
            catch (IOException exception)
            {
                LogNoFile(exception, id);
            }
            catch (PlayoutException exception)
            {
                LogNotSent(id, exception.Code);
                if (exception.Code == PlayoutErrors.AlreadyStarted)
                {
                    await KeepStartedAsync(id, cancellationToken);
                }
            }
        }

        await CancelOrphansAsync(station.Id, now, cancellationToken);
    }

    private async Task SendAsync(
        Guid stationId, string stationName, Guid id, StationClock clock, CancellationToken cancellationToken)
    {
        // Hors du verrou : l'envoi d'un fichier ne doit bloquer ni le plan ni les écrans.
        var (screen, item) = await LoadAsync(id, cancellationToken);
        var clearance = await AdClearance.LoadAsync(db, rules, stationId, clock, cancellationToken);
        if (screen is null || IsUpToDate(
            item, await RequestAsync(screen, stationName, clearance, upload: true, cancellationToken)))
        {
            return;
        }

        // Relu sous verrou : l'écran ou une validation a pu changer pendant l'envoi.
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await PlaceAds.LockAsync(db, cancellationToken);
        await using var scope = await PlayoutLock.TakeAsync(db, stationId, cancellationToken);
        (screen, item) = await LoadAsync(id, cancellationToken);
        if (screen is null || screen.LockedAt is not null || screen.WindowEnd <= clock.UtcNow)
        {
            return;
        }

        clearance = await AdClearance.LoadAsync(db, rules, stationId, clock, cancellationToken);
        var wanted = await RequestAsync(screen, stationName, clearance, upload: false, cancellationToken);
        if (IsUpToDate(item, wanted) || wanted?.Media.Any(m => m.MediaRef.Length == 0) == true)
        {
            return; // Un son arrivé entre-temps n'est pas encore envoyé : le passage suivant s'en charge.
        }

        if (wanted is null)
        {
            await plan.CancelAsync(stationId, item!.Id, cancellationToken);
        }
        else if (item is { Status: not PlayoutStatus.Cancelled })
        {
            await plan.ReplaceAsync(stationId, item.Id, wanted, cancellationToken);
        }
        else
        {
            screen.PlayoutItemId = (await plan.PublishAsync(stationId, wanted, cancellationToken)).Item.Id;
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<(AdBreak? Screen, PlayoutItem? Item)> LoadAsync(Guid id, CancellationToken cancellationToken)
    {
        var screen = await db.AdBreaks.Include(b => b.Placements)
            .SingleOrDefaultAsync(b => b.Id == id, cancellationToken);
        var item = screen?.PlayoutItemId is { } itemId
            ? await db.PlayoutItems.AsNoTracking().Include(i => i.Media)
                .SingleAsync(i => i.Id == itemId, cancellationToken)
            : null;
        return (screen, item);
    }

    /// <summary>
    /// Ce que l'écran doit contenir. Nul sans spot autorisé ou sans ses deux jingles : il ne passe pas du tout.
    /// </summary>
    private async Task<PlayoutRequest?> RequestAsync(
        AdBreak screen, string stationName, AdClearance clearance, bool upload, CancellationToken cancellationToken)
    {
        var spots = screen.Placements
            .Where(p => p.Status == AdPlacementStatus.Planned && clearance.MayAir(screen, p))
            .OrderBy(p => p.Position)
            .ToList();
        Guid[] jingles = [screen.OpeningJingleId, screen.ClosingJingleId];
        var jingleVersions = await db.AudioAssets.IgnoreQueryFilters()
            .Where(a => jingles.Contains(a.Id) && a.CurrentVersionId != null)
            .ToDictionaryAsync(a => a.Id, a => a.CurrentVersionId!.Value, cancellationToken);
        if (spots.Count == 0 || !jingleVersions.TryGetValue(screen.OpeningJingleId, out var opening)
            || !jingleVersions.TryGetValue(screen.ClosingJingleId, out var closing))
        {
            return null;
        }

        var campaignIds = spots.Select(s => s.CampaignId).ToList();
        var advertisers = await db.Campaigns.Where(c => campaignIds.Contains(c.Id))
            .Join(db.Advertisers, c => c.AdvertiserId, a => a.Id, (c, a) => new { c.Id, a.Name })
            .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
        var media = new List<PlayoutSound> { await SoundAsync(opening, stationName, upload, cancellationToken) };
        foreach (var spot in spots)
        {
            media.Add(await SoundAsync(
                spot.AudioVersionId!.Value, advertisers[spot.CampaignId], upload, cancellationToken));
        }

        media.Add(await SoundAsync(closing, stationName, upload, cancellationToken));
        return new(PlayoutSource.AdBreak, screen.Name, screen.DueAt, screen.WindowEnd, screen.Mode, media);
    }

    private async Task<PlayoutSound> SoundAsync(
        Guid versionId, string artist, bool upload, CancellationToken cancellationToken)
    {
        var version = await db.AudioVersions.SingleAsync(v => v.Id == versionId, cancellationToken);
        if (version.AzuracastMediaId is null && !upload)
        {
            return new(string.Empty, string.Empty, null, TimeSpan.Zero, versionId);
        }

        var asset = await db.AudioAssets.IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(a => a.Id == version.AssetId, cancellationToken);
        return await sounds.SendAsync(version, asset, artist, cancellationToken);
    }

    /// <summary>Un élément déjà jugé ne change plus : ce qui a été diffusé est diffusé.</summary>
    private static bool IsUpToDate(PlayoutItem? item, PlayoutRequest? wanted) => item switch
    {
        null or { Status: PlayoutStatus.Cancelled } => wanted is null,
        { Status: not (PlayoutStatus.Planned or PlayoutStatus.Synced) } => true,
        _ => wanted is not null && item.DueAt == wanted.DueAt && item.WindowEnd == wanted.WindowEnd
            && item.Mode == wanted.Mode && item.Label == wanted.Label
            && item.Media.OrderBy(m => m.Position).Select(m => (m.MediaRef, m.AudioVersionId))
                .SequenceEqual(wanted.Media.Select(m => (m.MediaRef, m.AudioVersionId))),
    };

    /// <summary>Trop tard pour changer : l'écran est figé, et ses spots redisent ce qui part vraiment.</summary>
    private async Task KeepStartedAsync(Guid id, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await PlaceAds.LockAsync(db, cancellationToken);
        var (screen, item) = await LoadAsync(id, cancellationToken);
        if (screen is null || item is null)
        {
            return;
        }

        var now = timeProvider.GetUtcNow();
        screen.LockedAt = now;
        var sent = item.Media.Select(m => m.AudioVersionId).ToHashSet();
        foreach (var placement in screen.Placements.Where(p =>
            p.Status == AdPlacementStatus.Cancelled && p.AudioVersionId is not null && sent.Contains(p.AudioVersionId)))
        {
            placement.Status = AdPlacementStatus.Planned;
        }

        db.Jobs.Add(PlaceAds.Request(now)); // Un spot gardé a pu être replacé ailleurs.
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Écran type supprimé, désactivé ou déplacé un autre jour : son élément ne doit plus passer.</summary>
    private async Task CancelOrphansAsync(Guid stationId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var orphans = await db.PlayoutItems
            .Where(i => i.StationId == stationId && i.Source == PlayoutSource.AdBreak && i.WindowEnd > now
                && (i.Status == PlayoutStatus.Planned || i.Status == PlayoutStatus.Synced)
                && !db.AdBreaks.Any(b => b.PlayoutItemId == i.Id))
            .Select(i => i.Id)
            .ToListAsync(cancellationToken);
        foreach (var id in orphans)
        {
            try
            {
                db.ChangeTracker.Clear();
                await plan.CancelAsync(stationId, id, cancellationToken);
            }
            catch (PlayoutException exception)
            {
                LogNotCancelled(id, exception.Code);
            }
        }
    }

    [LoggerMessage(LogLevel.Warning, "Écran {Id} non envoyé : {Code}. Nouvel essai au passage suivant.")]
    private partial void LogNotSent(Guid id, string code);

    [LoggerMessage(LogLevel.Error, "Écran {Id} non envoyé : fichier illisible.")]
    private partial void LogNoFile(Exception exception, Guid id);

    [LoggerMessage(LogLevel.Warning, "Élément {Id} d'un écran supprimé non annulé : {Code}.")]
    private partial void LogNotCancelled(Guid id, string code);
}
