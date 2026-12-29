using AzuraPortail.Core.Access;
using AzuraPortail.Core.Accounts;
using AzuraPortail.Core.Recordings;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Notifications;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Recordings;

/// <summary>Chaque minute : le créneau « enregistré » approche sans émission prête (PAD-02).</summary>
public sealed class RecordingWatcher(
    PortalDbContext db, RecordingService recordings, NotificationService notifications, TimeProvider timeProvider)
    : IJobHandler
{
    public const string Type = "recording.watch";

    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        if (await db.Stations.AsNoTracking().OrderBy(s => s.CreatedAt).FirstOrDefaultAsync(cancellationToken)
            is not { } station || StationClock.TryCreate(station.TimeZone, timeProvider) is not { } clock)
        {
            return;
        }

        var now = timeProvider.GetUtcNow();
        var due = (await recordings.SlotsAsync(cancellationToken))
            .Where(s => RecordingRules.AlertsDue(s.Start, now).Authors)
            .ToList();
        if (due.Count == 0)
        {
            return;
        }

        var dates = due.Select(s => s.Date).Distinct().ToList();
        var deposited = await db.Recordings.AsNoTracking().Include(r => r.Parts).Where(r => dates.Contains(r.Date))
            .ToListAsync(cancellationToken);
        var sounds = await recordings.StatusesAsync(deposited.SelectMany(r => r.Parts), cancellationToken);
        var shows = await db.Shows.AsNoTracking().Where(s => s.IsActive)
            .ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
        foreach (var slot in due.Where(s => shows.ContainsKey(s.ShowId)))
        {
            if (deposited.Find(r => RecordingService.Matches(r, slot)) is { } recording
                && RecordingService.Status(recording, sounds) == RecordingStatus.Ready)
            {
                continue;
            }

            var start = slot.Start.ToUniversalTime();
            var row = await db.RecordingAlerts.SingleOrDefaultAsync(
                a => a.ShowId == slot.ShowId && a.StartsAt == start, cancellationToken);
            if (row is null)
            {
                row = new RecordingAlert { StationId = station.Id, ShowId = slot.ShowId, StartsAt = start };
                db.RecordingAlerts.Add(row);
            }

            var managers = RecordingRules.AlertsDue(start, now).Managers;
            var data = new Dictionary<string, string>
            {
                ["label"] = shows[slot.ShowId],
                ["date"] = await db.LocalDateAsync(timeProvider, start, cancellationToken),
                ["limit"] = await db.LocalDateAsync(
                    timeProvider, RecordingRules.FrozenAt(start), cancellationToken),
            };

            // La marque et les notifications partent ensemble : ni doublon ni alerte perdue.
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            if (row.AuthorAlertedAt is null)
            {
                row.AuthorAlertedAt = now;
                var members = await db.Users.Include(u => u.Grants)
                    .Where(u => u.IsActive && u.Grants.Any(g => g.ShowId == slot.ShowId
                        && (g.Role == Role.Host || g.Role == Role.Contributor)))
                    .ToListAsync(cancellationToken);
                await NotifyAsync(members, data, cancellationToken);
                managers |= members.Count == 0; // Personne sur la fiche : les responsables tout de suite.
            }

            if (managers && row.ManagerAlertedAt is null)
            {
                row.ManagerAlertedAt = now;
                var chiefs = await db.Users.Include(u => u.Grants)
                    .Where(u => u.StationId == station.Id && u.IsActive
                        && u.Grants.Any(g => (g.Role == Role.Admin || g.Role == Role.StationManager)
                            && (g.ShowId == null || g.ShowId == slot.ShowId)))
                    .ToListAsync(cancellationToken);
                await NotifyAsync(chiefs, data, cancellationToken);
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
    }

    private async Task NotifyAsync(
        List<AppUser> users, Dictionary<string, string> data, CancellationToken cancellationToken)
    {
        foreach (var user in users)
        {
            await notifications.NotifyAsync(user, NotificationType.RecordingMissing, data, cancellationToken);
        }
    }
}
