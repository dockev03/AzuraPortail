using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Planning;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Notifications;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Schedules;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AzuraPortail.Infrastructure.Planning;

/// <param name="Start">Heure de la station.</param>
/// <param name="Conflict">Un direct publié depuis tombe dessus : le direct est prioritaire.</param>
public sealed record BookingView(
    Guid Id,
    Guid UserId,
    string Name,
    DateTimeOffset Start,
    DateTimeOffset End,
    string Reason,
    bool Conflict,
    bool CanCancel);

/// <summary>Réservation du studio (GRI-06).</summary>
public sealed class BookingService(
    PortalDbContext db,
    ScheduleService schedules,
    PlanningNotices notices,
    AuditLog audit,
    TimeProvider time)
{
    private const string ObjectType = "studio_booking";

    public async Task<IReadOnlyList<BookingView>> UpcomingAsync(
        Guid userId, bool manages, CancellationToken cancellationToken)
    {
        var clock = await ClockAsync(cancellationToken);
        var now = clock.UtcNow;
        var bookings = await db.StudioBookings.AsNoTracking().Where(b => b.EndsAt > now)
            .OrderBy(b => b.StartsAt).ToListAsync(cancellationToken);
        return await ViewsAsync(
            bookings, await ContentAsync(cancellationToken), clock, userId, manages, cancellationToken);
    }

    public async Task<string?> BookAsync(
        Guid userId, DateOnly date, TimeOnly from, TimeOnly to, string reason, CancellationToken cancellationToken)
    {
        var clock = await ClockAsync(cancellationToken);
        var text = reason.Trim();
        if (text.Length is 0 or > PlanningRules.MaxReasonLength || text.Any(char.IsControl)
            || PlanningRules.Booking(clock, date, from, to) is not var (start, end))
        {
            return PlanningErrors.BookingInvalid;
        }

        if (PlanningRules.FallsOnLive(await ContentAsync(cancellationToken), clock, start, end))
        {
            return PlanningErrors.BookingLive;
        }

        var booking = new StudioBooking
        {
            StationId = await db.Stations.Select(s => s.Id).SingleAsync(cancellationToken),
            UserId = userId,
            StartsAt = start,
            EndsAt = end,
            Reason = text,
        };
        db.StudioBookings.Add(booking);
        audit.Add(
            booking.StationId, AuditActions.BookingCreated, ObjectType, booking.Id, Label(clock, booking),
            after: new { booking.StartsAt, booking.EndsAt, booking.Reason });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException error)
            when (error.InnerException is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation })
        {
            return PlanningErrors.BookingOverlap;
        }

        return null;
    }

    public async Task<string?> CancelAsync(
        Guid userId, bool manages, Guid id, CancellationToken cancellationToken)
    {
        var clock = await ClockAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var booking = await db.StudioBookings.SingleOrDefaultAsync(b => b.Id == id, cancellationToken);
        if (booking is null || booking.EndsAt <= clock.UtcNow)
        {
            return PlanningErrors.NotFound;
        }

        if (booking.UserId != userId && !manages)
        {
            return PlanningErrors.Forbidden;
        }

        booking.DeletedAt = clock.UtcNow;
        audit.Add(
            booking.StationId, AuditActions.BookingCancelled, ObjectType, booking.Id, Label(clock, booking),
            before: new { booking.StartsAt, booking.EndsAt, booking.Reason });
        await db.SaveChangesAsync(cancellationToken);
        await notices.SendAsync(
            NotificationType.BookingCancelled, Data(clock, booking, string.Empty), [booking.UserId], userId,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>Réservations à venir sur lesquelles ce contenu de grille met un direct.</summary>
    public async Task<IReadOnlyList<BookingView>> ConflictsAsync(
        ScheduleContent content, CancellationToken cancellationToken)
    {
        var clock = await ClockAsync(cancellationToken);
        var now = clock.UtcNow;
        var bookings = await db.StudioBookings.AsNoTracking().Where(b => b.EndsAt > now)
            .OrderBy(b => b.StartsAt).ToListAsync(cancellationToken);
        return [.. (await ViewsAsync(bookings, content, clock, default, false, cancellationToken))
            .Where(b => b.Conflict)];
    }

    /// <summary>Prévient une fois la personne et les responsables. La réservation reste.</summary>
    public async Task WatchAsync(CancellationToken cancellationToken)
    {
        var clock = await ClockAsync(cancellationToken);
        var now = clock.UtcNow;
        var content = await ContentAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM station FOR NO KEY UPDATE", cancellationToken);
        var bookings = await db.StudioBookings.Where(b => b.EndsAt > now).ToListAsync(cancellationToken);
        foreach (var booking in bookings)
        {
            var conflict = PlanningRules.FallsOnLive(content, clock, booking.StartsAt, booking.EndsAt);
            if (conflict == (booking.ConflictNotifiedAt is not null))
            {
                continue;
            }

            booking.ConflictNotifiedAt = conflict ? now : null;
            if (conflict)
            {
                var name = await db.Users.IgnoreQueryFilters().Where(u => u.Id == booking.UserId)
                    .Select(u => u.Name).SingleAsync(cancellationToken);
                await notices.SendAsync(
                    NotificationType.BookingConflict, Data(clock, booking, name),
                    [booking.UserId, .. await notices.ManagersAsync(cancellationToken)], null, cancellationToken);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<IReadOnlyList<BookingView>> ViewsAsync(
        List<StudioBooking> bookings,
        ScheduleContent content,
        StationClock clock,
        Guid userId,
        bool manages,
        CancellationToken cancellationToken)
    {
        var ids = bookings.Select(b => b.UserId).Distinct().ToList();
        var names = await db.Users.IgnoreQueryFilters().Where(u => ids.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.Name, cancellationToken);
        return [.. bookings.Select(b => new BookingView(
            b.Id, b.UserId, names[b.UserId], clock.ToLocal(b.StartsAt), clock.ToLocal(b.EndsAt), b.Reason,
            PlanningRules.FallsOnLive(content, clock, b.StartsAt, b.EndsAt), manages || b.UserId == userId))];
    }

    private static string Label(StationClock clock, StudioBooking booking)
    {
        var local = clock.ToLocal(booking.StartsAt).DateTime;
        return $"{PlanningNotices.Day(DateOnly.FromDateTime(local))} {PlanningNotices.Hour(TimeOnly.FromDateTime(local))}";
    }

    private static Dictionary<string, string> Data(StationClock clock, StudioBooking booking, string name)
    {
        var local = clock.ToLocal(booking.StartsAt).DateTime;
        return new()
        {
            ["name"] = name,
            ["date"] = PlanningNotices.Day(DateOnly.FromDateTime(local)),
            ["time"] = PlanningNotices.Hour(TimeOnly.FromDateTime(local)),
        };
    }

    private async Task<ScheduleContent> ContentAsync(CancellationToken cancellationToken) =>
        (await schedules.PublishedAsync(cancellationToken))?.ToContent() ?? ScheduleContent.Empty;

    private async Task<StationClock> ClockAsync(CancellationToken cancellationToken) => StationClock.TryCreate(
        await db.Stations.Select(s => s.TimeZone).SingleAsync(cancellationToken), time)!;
}
