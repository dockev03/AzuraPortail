using AzuraPortail.Core.Access;
using AzuraPortail.Core.Accounts;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Segments;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Notifications;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AzuraPortail.Infrastructure.Segments;

/// <summary>
/// Chaque minute : les chroniques périmées (CHR-04), les alertes de créneau vide et le son de secours
/// (CHR-05). Le secours entre au plan 48 h à l'avance : il passe même si le portail tombe.
/// </summary>
public sealed partial class SlotWatcher(
    PortalDbContext db,
    SegmentService segments,
    PlayoutSounds sounds,
    PlayoutPlan plan,
    NotificationService notifications,
    TimeProvider timeProvider,
    ILogger<SlotWatcher> logger) : IJobHandler
{
    public const string Type = "slot.watch";

    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    /// <summary>Un passage dont l'heure est venue peut encore commencer dans sa tolérance.</summary>
    private static readonly TimeSpan _late = TimeSpan.FromMinutes(SegmentRules.MaxToleranceMinutes);

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        if (await db.Stations.AsNoTracking().OrderBy(s => s.CreatedAt).FirstOrDefaultAsync(cancellationToken)
            is not { } station || StationClock.TryCreate(station.TimeZone, timeProvider) is not { } clock)
        {
            return;
        }

        await ExpireAsync(station.Id, cancellationToken);
        await AlertAsync(station.Id, clock, TimeSpan.FromMinutes(station.EmptySlotAlertMinutes), cancellationToken);
        await FallbacksAsync(station.Id, clock, cancellationToken);
    }

    private async Task ExpireAsync(Guid stationId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var expired = await db.Segments
            .Where(s => s.StationId == stationId && s.WindowEnd > now.AddDays(-1)
                && (s.Status == SegmentStatus.Submitted || s.Status == SegmentStatus.Approved)
                && db.AudioAssets.Any(a => a.Id == s.AudioAssetId && a.ExpiresAt <= now))
            .Select(s => s.Id)
            .ToListAsync(cancellationToken);
        foreach (var id in expired)
        {
            db.ChangeTracker.Clear();
            await using var scope = await PlayoutLock.TakeAsync(db, stationId, cancellationToken);
            var segment = await db.Segments.SingleAsync(s => s.Id == id, cancellationToken);
            if (segment.Status is not (SegmentStatus.Submitted or SegmentStatus.Approved))
            {
                continue;
            }

            try
            {
                await segments.ExpireAsync(segment, cancellationToken);
                await scope.CommitAsync(cancellationToken);
            }
            catch (PlayoutException exception)
            {
                LogFailed(id, exception.Code);
            }
        }
    }

    private async Task AlertAsync(
        Guid stationId, StationClock clock, TimeSpan lead, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        await using var scope = await PlayoutLock.TakeAsync(db, stationId, cancellationToken);
        var now = timeProvider.GetUtcNow();
        var dates = await SlotCalendar.LoadAsync(db, clock, now, now + lead + Interval, cancellationToken);
        foreach (var date in dates.Where(d => !d.IsFilled))
        {
            var (authors, managers) = SegmentRules.AlertsDue(date.Occurrence.Utc, lead, now);
            if (!authors)
            {
                continue;
            }

            var row = await RowAsync(stationId, date.Slot.Id, date.Occurrence.Utc, cancellationToken);
            var data = new Dictionary<string, string>
            {
                ["label"] = date.Show.Name,
                ["date"] = await db.LocalDateAsync(timeProvider, date.Occurrence.Utc, cancellationToken),
            };
            if (row.AuthorAlertedAt is null)
            {
                row.AuthorAlertedAt = now;
                var members = await AuthorsAsync(date, cancellationToken);
                await NotifyAsync(members, data, cancellationToken);
                managers |= members.Count == 0; // Personne à prévenir sur la fiche : les responsables tout de suite.
            }

            if (managers && row.ManagerAlertedAt is null)
            {
                row.ManagerAlertedAt = now;
                await NotifyAsync(await ManagersAsync(stationId, date.Show.Id, cancellationToken), data,
                    cancellationToken);
            }
        }

        await scope.CommitAsync(cancellationToken);
    }

    /// <summary>Les auteurs d'un son en attente ou écarté, sinon les personnes de la fiche.</summary>
    private async Task<List<AppUser>> AuthorsAsync(SlotDate date, CancellationToken cancellationToken)
    {
        var authors = date.Segments.Select(s => s.AuthorId).Distinct().ToList();
        return await db.Users.Include(u => u.Grants)
            .Where(u => u.IsActive && (authors.Count > 0
                ? authors.Contains(u.Id)
                : u.Grants.Any(g => g.ShowId == date.Show.Id
                    && (g.Role == Role.Host || g.Role == Role.Contributor))))
            .ToListAsync(cancellationToken);
    }

    private Task<List<AppUser>> ManagersAsync(Guid stationId, Guid showId, CancellationToken cancellationToken) =>
        db.Users.Include(u => u.Grants)
            .Where(u => u.StationId == stationId && u.IsActive
                && u.Grants.Any(g => (g.Role == Role.Admin || g.Role == Role.StationManager)
                    && (g.ShowId == null || g.ShowId == showId)))
            .ToListAsync(cancellationToken);

    private async Task NotifyAsync(
        List<AppUser> users, Dictionary<string, string> data, CancellationToken cancellationToken)
    {
        foreach (var user in users)
        {
            await notifications.NotifyAsync(user, NotificationType.SlotEmpty, data, cancellationToken);
        }
    }

    private async Task<SlotOccurrence> RowAsync(
        Guid stationId, Guid slotId, DateTimeOffset dueAt, CancellationToken cancellationToken)
    {
        var row = await db.SlotOccurrences.SingleOrDefaultAsync(
            o => o.SlotId == slotId && o.DueAt == dueAt, cancellationToken);
        if (row is null)
        {
            row = new SlotOccurrence { StationId = stationId, SlotId = slotId, DueAt = dueAt };
            db.SlotOccurrences.Add(row);
        }

        return row;
    }

    private sealed record Fallback(Guid SlotId, DateTimeOffset DueAt, PlayoutRequest Request);

    private async Task FallbacksAsync(Guid stationId, StationClock clock, CancellationToken cancellationToken)
    {
        // Hors du verrou : les fichiers partent d'abord vers AzuraCast.
        db.ChangeTracker.Clear();
        var media = await SendFallbacksAsync(cancellationToken);

        db.ChangeTracker.Clear();
        await using var scope = await PlayoutLock.TakeAsync(db, stationId, cancellationToken);
        var now = timeProvider.GetUtcNow();
        var dates = await SlotCalendar.LoadAsync(
            db, clock, now - _late, now + PlayoutPlan.Horizon, cancellationToken);
        var wanted = new Dictionary<(Guid, DateTimeOffset), Fallback>();
        foreach (var date in dates.Where(d => !d.IsSent))
        {
            if (date.Slot.FallbackVersionId is not { } versionId || !media.TryGetValue(versionId, out var sound))
            {
                continue;
            }

            var dueAt = date.Occurrence.Utc;
            var lastStart = SegmentRules.LastStart(
                dueAt.AddMinutes(date.Slot.ToleranceMinutes), sound.ExpiresAt);
            if (lastStart > now && !SegmentRules.IsExpiredFor(dueAt, date.Slot.Mode, sound.ExpiresAt))
            {
                wanted[(date.Slot.Id, dueAt)] = new(date.Slot.Id, dueAt, new PlayoutRequest(
                    PlayoutSource.Fallback, $"{date.Show.Name} : secours", dueAt, lastStart, date.Slot.Mode,
                    [sound.Media]));
            }
        }

        var rows = await db.SlotOccurrences.Where(o => o.StationId == stationId && o.FallbackItemId != null)
            .ToListAsync(cancellationToken);
        var keys = rows.Select(r => (r.SlotId, r.DueAt)).Union(wanted.Keys).ToList();
        foreach (var (slotId, dueAt) in keys)
        {
            try
            {
                await ReconcileAsync(
                    stationId, await RowAsync(stationId, slotId, dueAt, cancellationToken),
                    wanted.GetValueOrDefault((slotId, dueAt))?.Request, now, cancellationToken);
            }
            catch (PlayoutException exception)
            {
                LogFailed(slotId, exception.Code);
            }
        }

        await scope.CommitAsync(cancellationToken);
    }

    private sealed record FallbackSound(PlayoutSound Media, DateTimeOffset? ExpiresAt);

    /// <summary>Sons de secours utilisables, par version. Un son à la corbeille ou périmé n'en est plus un.</summary>
    private async Task<Dictionary<Guid, FallbackSound>> SendFallbacksAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var chosen = await db.SegmentSlots.AsNoTracking()
            .Where(s => s.FallbackVersionId != null)
            .Join(db.AudioVersions, s => s.FallbackVersionId, v => v.Id, (s, v) => new { s.ShowId, Version = v.Id })
            .Distinct()
            .ToListAsync(cancellationToken);
        Dictionary<Guid, FallbackSound> ready = [];
        foreach (var (showId, versionId) in chosen.Select(c => (c.ShowId, c.Version)).DistinctBy(c => c.Version))
        {
            var version = await db.AudioVersions.SingleAsync(v => v.Id == versionId, cancellationToken);
            var sound = await db.AudioAssets.AsNoTracking()
                .SingleOrDefaultAsync(a => a.Id == version.AssetId, cancellationToken);
            var show = await db.Shows.AsNoTracking().SingleOrDefaultAsync(s => s.Id == showId, cancellationToken);
            if (sound is null || show is null || sound.ExpiresAt <= now)
            {
                continue;
            }

            try
            {
                ready[versionId] = new(
                    await sounds.SendAsync(version, sound, show.Name, cancellationToken), sound.ExpiresAt);
            }
            catch (AzuraCastException exception)
            {
                LogFailed(versionId, exception.Code);
            }
            catch (IOException)
            {
                LogFailed(versionId, "audio_unavailable");
            }
        }

        return ready;
    }

    private async Task ReconcileAsync(
        Guid stationId, SlotOccurrence row, PlayoutRequest? wanted, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var item = row.FallbackItemId is { } itemId
            ? await db.PlayoutItems.Include(i => i.Media).SingleAsync(i => i.Id == itemId, cancellationToken)
            : null;
        var isOpen = item is { StudioStartedAt: null, Status: PlayoutStatus.Planned or PlayoutStatus.Synced };
        if (wanted is null)
        {
            // Fenêtre passée : le jugement s'en charge.
            if (isOpen && item!.WindowEnd > now)
            {
                await plan.CancelAsync(stationId, item.Id, cancellationToken);
                row.FallbackItemId = null;
            }

            return;
        }

        if (item is null || item.Status == PlayoutStatus.Cancelled)
        {
            row.FallbackItemId = (await plan.PublishAsync(stationId, wanted, cancellationToken)).Item.Id;
        }
        else if (isOpen && (item.WindowEnd != wanted.WindowEnd || item.Mode != wanted.Mode
            || item.Media[0].MediaRef != wanted.Media[0].MediaRef))
        {
            await plan.ReplaceAsync(stationId, item.Id, wanted, cancellationToken);
        }
    }

    [LoggerMessage(LogLevel.Warning, "Créneaux : {Id} non traité : {Code}. Nouvel essai au passage suivant.")]
    private partial void LogFailed(Guid id, string code);
}
