using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Planning;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Schedules;
using AzuraPortail.Infrastructure.Texts;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Planning;

/// <summary>Flux iCal personnel : une adresse secrète par personne, remplaçable et révocable.</summary>
public sealed class CalendarFeeds(PortalDbContext db, ScheduleService schedules, AuditLog audit, TimeProvider time)
{
    private const string ObjectType = "calendar_feed";

    private const int PastDays = 7;

    /// <summary>Date de création de l'adresse en service, ou nulle.</summary>
    public Task<DateTimeOffset?> IssuedAtAsync(Guid userId, CancellationToken cancellationToken) =>
        db.CalendarFeeds.Where(f => f.UserId == userId).Select(f => (DateTimeOffset?)f.IssuedAt)
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>Crée ou remplace l'adresse. Le jeton n'est rendu qu'ici.</summary>
    public async Task<string> IssueAsync(Guid userId, CancellationToken cancellationToken)
    {
        var token = SecretToken.Create();
        var feed = await db.CalendarFeeds.SingleOrDefaultAsync(f => f.UserId == userId, cancellationToken);
        if (feed is null)
        {
            feed = new()
            {
                StationId = await db.Stations.Select(s => s.Id).SingleAsync(cancellationToken),
                UserId = userId,
                TokenHash = SecretToken.Hash(token),
            };
            db.CalendarFeeds.Add(feed);
        }

        feed.TokenHash = SecretToken.Hash(token);
        feed.IssuedAt = time.GetUtcNow();
        audit.Add(feed.StationId, AuditActions.CalendarFeedIssued, ObjectType, feed.Id, string.Empty);
        await db.SaveChangesAsync(cancellationToken);
        return token;
    }

    public async Task RevokeAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (await db.CalendarFeeds.SingleOrDefaultAsync(f => f.UserId == userId, cancellationToken) is not { } feed)
        {
            return;
        }

        db.CalendarFeeds.Remove(feed);
        audit.Add(feed.StationId, AuditActions.CalendarFeedRevoked, ObjectType, feed.Id, string.Empty);
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Le calendrier de la personne : ses créneaux, ses absences, ses réservations, sans nom d'autrui. Nul : adresse
    /// inconnue ou révoquée, ou compte hors service.
    /// </summary>
    public async Task<string?> ReadAsync(string token, CancellationToken cancellationToken)
    {
        var hash = SecretToken.Hash(token);
        var userId = await db.CalendarFeeds.Where(f => f.TokenHash == hash)
            .Join(db.Users.Where(u => u.IsActive), f => f.UserId, u => u.Id, (f, _) => (Guid?)f.UserId)
            .SingleOrDefaultAsync(cancellationToken);
        if (userId is not { } me)
        {
            return null;
        }

        var station = await db.Stations.AsNoTracking().SingleAsync(cancellationToken);
        var clock = StationClock.TryCreate(station.TimeZone, time)!;
        var today = clock.Today;
        var first = today.AddDays(-PastDays);
        var last = today.AddDays(PlanningRules.ShiftHorizonDays);
        var events = new List<CalendarEvent>();

        var hosted = await db.RoleGrants.Where(g => g.UserId == me && g.Role == Role.Host && g.ShowId != null)
            .Select(g => g.ShowId!.Value).ToListAsync(cancellationToken);
        var approved = await db.Replacements.AsNoTracking()
            .Where(r => (r.AbsentId == me || r.SubstituteId == me) && r.Status == ReplacementStatus.Approved
                && r.Date >= first && r.Date <= last)
            .ToListAsync(cancellationToken);
        var content = (await schedules.PublishedAsync(cancellationToken))?.ToContent() ?? ScheduleContent.Empty;
        var shows = await db.Shows.IgnoreQueryFilters().ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
        foreach (var shift in PlanningRules.Shifts(content, clock, first, last))
        {
            var replacements = approved.Where(r =>
                r.ShowId == shift.ShowId && r.Date == shift.Date && r.SlotKey == shift.SlotKey).ToList();
            var covering = replacements.Any(r => r.SubstituteId == me);
            if (!covering && (!hosted.Contains(shift.ShowId) || replacements.Any(r => r.AbsentId == me)))
            {
                continue;
            }

            events.Add(new(
                $"{shift.Date:yyyyMMdd}-{shift.SlotKey:N}@azuraportail",
                covering
                    ? ServerTexts.Get("ics.replacement", new Dictionary<string, string> { ["show"] = shows[shift.ShowId] })
                    : shows[shift.ShowId],
                shift.StartUtc, shift.EndUtc));
        }

        var absences = await db.Absences.AsNoTracking().Where(a => a.UserId == me && a.To >= first)
            .OrderBy(a => a.From).ToListAsync(cancellationToken);
        events.AddRange(absences.Select(a => new CalendarEvent(
            $"{a.Id:N}@azuraportail", ServerTexts.Get("ics.absence"),
            new DateTimeOffset(a.From.ToDateTime(default), TimeSpan.Zero),
            new DateTimeOffset(a.To.ToDateTime(default), TimeSpan.Zero),
            AllDay: true)));

        var since = clock.DayOf(first).StartUtc;
        var bookings = await db.StudioBookings.AsNoTracking().Where(b => b.UserId == me && b.EndsAt > since)
            .OrderBy(b => b.StartsAt).ToListAsync(cancellationToken);
        events.AddRange(bookings.Select(b => new CalendarEvent(
            $"{b.Id:N}@azuraportail",
            ServerTexts.Get("ics.booking", new Dictionary<string, string> { ["reason"] = b.Reason }),
            b.StartsAt, b.EndsAt)));

        return ICalendar.Write(station.Name, events, clock.UtcNow);
    }
}
