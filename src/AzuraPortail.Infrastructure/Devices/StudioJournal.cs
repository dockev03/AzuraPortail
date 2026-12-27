using System.Security.Cryptography;
using System.Text.Json;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Plays;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Notifications;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AzuraPortail.Infrastructure.Devices;

/// <summary>Passage annoncé par AntennaLive, déjà contrôlé par la route.</summary>
public sealed record StudioPlay(
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    Guid? PlanItemId,
    Guid? MediaId,
    int? MediaPosition,
    string? Title,
    string? Artist,
    string? Isrc,
    string Source);

public enum StudioPlayResult
{
    Stored,
    Conflict,
    ClockSkew,
}

/// <summary>Ce que le studio montre de lui : micro et titre en cours.</summary>
public sealed record StudioDesk(bool MicOpen, string? Title, string? Artist);

/// <summary>Ce que le studio envoie : passages réels et état du direct (STU-02, STU-03).</summary>
public sealed class StudioJournal(
    PortalDbContext db,
    LiveMonitor live,
    StudioHandover handover,
    JobQueue queue,
    NotificationService notifications,
    TimeProvider timeProvider)
{
    /// <summary>Ligne de <c>play_cursor</c> : dernier instant où le studio n'avait plus rien à envoyer.</summary>
    public const string Source = "studio";

    public static readonly TimeSpan MaxClockSkew = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan _alertInterval = TimeSpan.FromDays(1);

    /// <summary>Enregistre un passage. Un renvoi identique ne change rien, un contenu différent est refusé.</summary>
    public async Task<StudioPlayResult> StoreAsync(
        Guid stationId, string deviceName, Guid eventId, StudioPlay sent, CancellationToken cancellationToken)
    {
        // Le même instant peut être écrit avec un autre décalage : l'empreinte porte sur l'heure UTC.
        sent = sent with { StartedAt = sent.StartedAt.ToUniversalTime(), EndedAt = sent.EndedAt.ToUniversalTime() };
        var fingerprint = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(sent)));
        var id = eventId.ToString();
        if (await CompareAsync(stationId, id, fingerprint, cancellationToken) is { } known)
        {
            return known;
        }

        if (sent.StartedAt > timeProvider.GetUtcNow() + MaxClockSkew)
        {
            await AlertClockAsync(stationId, deviceName, cancellationToken);
            return StudioPlayResult.ClockSkew;
        }

        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            db.Plays.Add(new Play
            {
                StationId = stationId,
                EventId = id,
                Origin = PlayOrigin.Studio,
                StartedAt = sent.StartedAt,
                EndedAt = sent.EndedAt,
                MediaRef = await db.AudioVersions.Where(v => v.Id == sent.MediaId)
                    .Select(v => v.AzuracastMediaId).SingleOrDefaultAsync(cancellationToken),
                AudioVersionId = sent.MediaId,
                PlanItemId = sent.PlanItemId,
                MediaPosition = await ProvenPositionAsync(sent, cancellationToken),
                Title = sent.Title,
                Artist = sent.Artist,
                Isrc = sent.Isrc,
                Live = true,
                Fingerprint = fingerprint,
            });
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                if (sent.PlanItemId is not null)
                {
                    // Sans attendre la tâche périodique : le H24 ne doit pas rejouer ce que le studio a passé.
                    await queue.EnqueueAsync(
                        PlanSettler.Type, new { }, stationId, dedupKey: $"{PlanSettler.Type}:{id}",
                        cancellationToken: cancellationToken);
                }

                await transaction.CommitAsync(cancellationToken);
                return StudioPlayResult.Stored;
            }
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation,
            })
            {
                db.ChangeTracker.Clear();
            }
        }

        // Le même passage vient d'arriver par une autre requête.
        return (await CompareAsync(stationId, id, fingerprint, cancellationToken))!.Value;
    }

    /// <summary>État du direct. Zéro passage en attente : le journal du studio est complet à cet instant.</summary>
    public async Task ReportAsync(
        Guid stationId, bool isLive, int pendingPlays, long planRevision, int missingMedia,
        IReadOnlyCollection<Guid> keptItems, StudioDesk desk, CancellationToken cancellationToken)
    {
        var takesAir = isLive && !await StudioHandover.IsStudioLiveAsync(
            db, stationId, timeProvider.GetUtcNow(), cancellationToken);
        await live.UpdateAsync(stationId, LiveSource.Studio, isLive, cancellationToken);
        await db.LiveSignals.Where(s => s.StationId == stationId && s.Source == LiveSource.Studio)
            .ExecuteUpdateAsync(
                set => set.SetProperty(s => s.MicOpen, desk.MicOpen)
                    .SetProperty(s => s.Title, desk.Title)
                    .SetProperty(s => s.Artist, desk.Artist),
                cancellationToken);
        if (takesAir)
        {
            // Prise d'antenne : sans attendre la tâche périodique.
            await queue.EnqueueAsync(StudioHandover.Type, new { }, stationId, cancellationToken: cancellationToken);
        }

        await TrackMicAsync(stationId, isLive, desk.MicOpen, cancellationToken);

        // D'abord les éléments gardés : ils ne doivent jamais passer pour appliqués.
        await MarkKeptAsync(stationId, planRevision, keptItems, cancellationToken);

        // Révision appliquée et toutes les copies faites : le studio jouera le nouveau contenu (STU-05).
        if (missingMedia == 0)
        {
            var appliedAt = timeProvider.GetUtcNow();
            await db.StudioAlerts
                .Where(a => a.StationId == stationId && a.AppliedStudioAt == null && a.KeptByStudioAt == null
                    && a.Revision <= planRevision)
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.AppliedStudioAt, appliedAt), cancellationToken);
        }
        if (pendingPlays > 0)
        {
            return;
        }

        var now = timeProvider.GetUtcNow();
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO play_cursor (id, station_id, source, last_success_at, created_at, updated_at)
            VALUES ({Guid.CreateVersion7()}, {stationId}, {Source}, {now}, {now}, {now})
            ON CONFLICT (station_id, source) DO UPDATE SET last_success_at = {now}, updated_at = {now}
            """,
            cancellationToken);
        if (!isLive)
        {
            await handover.GiveBackAsync(stationId, cancellationToken);
        }
    }

    /// <summary>
    /// Temps de parole (PIL-05) : la période en cours est prolongée, ou fermée au changement de micro. Après un
    /// silence du studio, rien n'est supposé entre les deux.
    /// </summary>
    private async Task TrackMicAsync(Guid stationId, bool isLive, bool micOpen, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var last = await db.StudioSpans.Where(s => s.StationId == stationId)
            .OrderByDescending(s => s.EndedAt)
            .FirstOrDefaultAsync(cancellationToken);
        var continued = last is not null && now - last.EndedAt < LiveSignal.MaxAge;
        if (continued)
        {
            last!.EndedAt = now;
        }

        if (isLive && (!continued || last!.MicOpen != micOpen))
        {
            db.StudioSpans.Add(new() { StationId = stationId, StartedAt = now, EndedAt = now, MicOpen = micOpen });
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Seul le dernier changement connu du studio est concerné : les précédents ont pu être appliqués avant que
    /// l'élément commence.
    /// </summary>
    private async Task MarkKeptAsync(
        Guid stationId, long planRevision, IReadOnlyCollection<Guid> keptItems, CancellationToken cancellationToken)
    {
        if (keptItems.Count == 0)
        {
            return;
        }

        var alerts = await db.StudioAlerts
            .Where(a => a.StationId == stationId && keptItems.Contains(a.PlayoutItemId) && a.Revision <= planRevision)
            .ToListAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        foreach (var group in alerts.GroupBy(a => a.PlayoutItemId))
        {
            group.MaxBy(a => a.Revision)!.KeptByStudioAt ??= now;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Marqueur du studio (STU-06). Mêmes règles de renvoi que pour un passage.</summary>
    public async Task<StudioPlayResult> StoreEventAsync(
        Guid stationId, string deviceName, Guid eventId, string type, DateTimeOffset at, string? label,
        CancellationToken cancellationToken)
    {
        // À la milliseconde : PostgreSQL ne garde pas plus fin, un renvoi doit se comparer à l'identique.
        at = DateTimeOffset.FromUnixTimeMilliseconds(at.ToUnixTimeMilliseconds());
        async Task<StudioPlayResult?> KnownAsync() =>
            await db.AirEvents.AsNoTracking()
                .SingleOrDefaultAsync(e => e.StationId == stationId && e.EventId == eventId, cancellationToken)
                is not { } known
                ? null
                : known.Type == type && known.At == at && known.Label == label
                    ? StudioPlayResult.Stored
                    : StudioPlayResult.Conflict;

        if (await KnownAsync() is { } result)
        {
            return result;
        }

        if (at > timeProvider.GetUtcNow() + MaxClockSkew)
        {
            await AlertClockAsync(stationId, deviceName, cancellationToken);
            return StudioPlayResult.ClockSkew;
        }

        db.AirEvents.Add(new AirEvent
        {
            StationId = stationId,
            EventId = eventId,
            Type = type,
            At = at,
            Label = label,
            DeviceName = deviceName,
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return StudioPlayResult.Stored;
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
        })
        {
            db.ChangeTracker.Clear();
            return (await KnownAsync())!.Value;
        }
    }

    private async Task<StudioPlayResult?> CompareAsync(
        Guid stationId, string eventId, string fingerprint, CancellationToken cancellationToken)
    {
        var known = await db.Plays.AsNoTracking()
            .SingleOrDefaultAsync(p => p.StationId == stationId && p.EventId == eventId, cancellationToken);
        return known is null ? null
            : known.Fingerprint == fingerprint ? StudioPlayResult.Stored
            : StudioPlayResult.Conflict;
    }

    /// <summary>
    /// Place du son dans l'élément. Nulle si l'élément a été remplacé depuis : le passage est gardé, mais il ne
    /// prouve pas le nouveau son.
    /// </summary>
    private async Task<int?> ProvenPositionAsync(StudioPlay sent, CancellationToken cancellationToken) =>
        await db.PlayoutItemMedia.AnyAsync(
            m => m.ItemId == sent.PlanItemId && m.Position == sent.MediaPosition && m.AudioVersionId == sent.MediaId,
            cancellationToken)
            ? sent.MediaPosition
            : null;

    /// <summary>Une alerte par jour au plus : le studio renvoie le même passage jusqu'à l'accusé.</summary>
    private async Task AlertClockAsync(Guid stationId, string deviceName, CancellationToken cancellationToken)
    {
        await using var scope = await PlayoutLock.TakeAsync(db, stationId, cancellationToken);
        var since = timeProvider.GetUtcNow() - _alertInterval;
        if (await db.Notifications.AnyAsync(
            n => n.StationId == stationId && n.Type == NotificationType.StudioClockSkew && n.CreatedAt > since,
            cancellationToken))
        {
            return;
        }

        var admins = await db.Users
            .Where(u => u.StationId == stationId && u.IsActive && u.Grants.Any(g => g.Role == Role.Admin))
            .ToListAsync(cancellationToken);
        var data = new Dictionary<string, string> { ["device"] = deviceName };
        foreach (var admin in admins)
        {
            await notifications.NotifyAsync(admin, NotificationType.StudioClockSkew, data, cancellationToken);
        }

        await scope.CommitAsync(cancellationToken);
    }
}
