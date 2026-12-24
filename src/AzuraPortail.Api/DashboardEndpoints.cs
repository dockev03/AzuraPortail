using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Segments;

using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Segments;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Api;

/// <summary>Tableau de bord (SOC-02). Chaque bloc dépend des droits : un bloc sans droit est nul.</summary>
public static class DashboardEndpoints
{
    private const int MaxLines = 20;

    private static readonly TimeSpan _ahead = TimeSpan.FromDays(7);

    private static readonly TimeSpan _onAirTimeout = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Une ligne et de quoi ouvrir son action : la chronique (<paramref name="SegmentId"/>) ou le rendez-vous à
    /// remplir (<paramref name="SlotId"/> et la date).
    /// </summary>
    public sealed record Line(
        Guid ShowId, string Show, string? Title, DateOnly Date, TimeOnly Time, Guid? SlotId, Guid? SegmentId,
        string? Status);

    public sealed record DashboardView(
        IReadOnlyList<Line>? ToProvide, IReadOnlyList<Line>? ToApprove, IReadOnlyList<Line>? EmptySlots);

    public sealed record OnAirView(string? Title, string? Artist, bool IsLive);

    public static void MapDashboard(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/api/dashboard", async (
            HttpContext context,
            PortalDbContext db,
            TimeProvider time,
            CancellationToken cancellationToken) =>
            await BuildAsync(context.Features.GetRequiredFeature<SignedInUser>(), db, time, cancellationToken))
            .RequireActiveAccount();

        // À part : AzuraCast lent ou en panne ne retarde pas le reste.
        routes.MapGet("/api/dashboard/on-air", async (
            IAzuraCastClient azuraCast, CancellationToken cancellationToken) =>
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(_onAirTimeout);
            try
            {
                var now = await azuraCast.GetNowPlayingAsync(limit.Token);
                var song = now.NowPlayingTrack?.Song;
                return Results.Ok(new OnAirView(song?.Title ?? song?.Text, song?.Artist, now.Live.IsLive));
            }
            catch (Exception exception) when (exception is AzuraCastException
                || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                return ApiErrors.Problem(StatusCodes.Status503ServiceUnavailable, "playout_unreachable");
            }
        }).RequireActiveAccount();
    }

    private static async Task<DashboardView> BuildAsync(
        SignedInUser user, PortalDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        var rights = user.Rights;
        var clock = await SegmentEndpoints.ClockAsync(db, time, cancellationToken);
        var now = clock.UtcNow;
        var shows = await db.Shows.AsNoTracking().ToDictionaryAsync(s => s.Id, cancellationToken);
        var dates = await SlotCalendar.LoadAsync(db, clock, now, now + _ahead, cancellationToken);
        var open = await db.Segments.AsNoTracking()
            .Where(s => s.WindowEnd > now && s.Status != SegmentStatus.Withdrawn)
            .OrderBy(s => s.DueAt).ThenBy(s => s.Id)
            .ToListAsync(cancellationToken);

        // « À rendre » vise les fiches de la personne, pas tout ce qu'un responsable pourrait déposer.
        var memberships = await db.RoleGrants
            .Where(g => g.UserId == user.UserId && (g.Role == Role.Host || g.Role == Role.Contributor))
            .Select(g => g.ShowId)
            .ToListAsync(cancellationToken);
        var mine = shows.Keys
            .Where(id => (memberships.Contains(id) || memberships.Contains(null))
                && rights.Allows(PortalAction.SubmitSegments, AccessLevel.Write, id))
            .ToHashSet();

        var delegated = await db.ShowMemberPolicies.AsNoTracking()
            .Where(p => p.UserId == user.UserId && p.CanApprove)
            .ToDictionaryAsync(p => p.ShowId, cancellationToken);
        var actor = new SegmentActor(user.UserId, rights);
        var approves = shows.Keys
            .Where(id => SegmentService.CanApprove(actor, id, delegated.GetValueOrDefault(id)))
            .ToHashSet();

        Line OfSegment(Segment segment)
        {
            var due = SegmentEndpoints.Local(clock, segment.DueAt);
            return new(
                segment.ShowId, shows[segment.ShowId].Name, segment.Title, due.Date, due.Time, segment.SlotId,
                segment.Id, segment.Status);
        }

        Line OfSlot(SlotDate date)
        {
            var due = SegmentEndpoints.Local(clock, date.Occurrence.Utc);
            return new(
                date.Show.Id, date.Show.Name, null, date.Occurrence.Date, due.Time, date.Slot.Id, null, null);
        }

        IReadOnlyList<Line>? toProvide = mine.Count == 0 ? null :
        [
            .. open.Where(s => s.AuthorId == user.UserId && mine.Contains(s.ShowId)
                    && s.Status is SegmentStatus.Rejected or SegmentStatus.Expired)
                .Select(OfSegment)
                .Concat(dates.Where(d => mine.Contains(d.Show.Id) && d.Segments.Count == 0).Select(OfSlot))
                .OrderBy(l => l.Date).ThenBy(l => l.Time)
                .Take(MaxLines),
        ];
        IReadOnlyList<Line>? toApprove = approves.Count == 0 ? null :
        [
            .. open.Where(s => s.Status == SegmentStatus.Submitted && approves.Contains(s.ShowId))
                .Take(MaxLines).Select(OfSegment),
        ];
        IReadOnlyList<Line>? empty = !rights.Allows(PortalAction.PublishSchedule, AccessLevel.Write) ? null :
        [
            .. dates.Where(d => !d.IsFilled).Take(MaxLines).Select(OfSlot),
        ];
        return new(toProvide, toApprove, empty);
    }
}
