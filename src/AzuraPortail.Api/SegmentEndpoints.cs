using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Segments;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using AzuraPortail.Infrastructure.Segments;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Api;

public static class SegmentEndpoints
{
    private const int MaxListed = 200;
    private const int MaxPolicies = 100;
    private const int NextOccurrences = 8;

    /// <summary>Passages déjà passés encore affichés.</summary>
    private static readonly TimeSpan _history = TimeSpan.FromDays(14);

    /// <summary>Heure de la station, et ce qu'un changement d'heure lui a fait.</summary>
    public sealed record LocalTimeView(DateOnly Date, TimeOnly Time);

    public sealed record ConflictView(string? Label, DateOnly Date, TimeOnly Time, int DurationMs);

    public sealed record CheckView(
        DateOnly Date,
        TimeOnly Time,
        bool Shifted,
        bool Repeated,
        IReadOnlyList<ConflictView> Conflicts,
        IReadOnlyList<LocalTimeView> FreeTimes);

    /// <summary>
    /// <paramref name="VersionId"/> : la version à écouter. <paramref name="Outcome"/> : ce que dit la preuve
    /// (<c>aired</c>, <c>partial</c>, <c>missed</c>), ou <c>not_sent</c> si la fenêtre est passée sans envoi.
    /// </summary>
    public sealed record SegmentView(
        Guid Id,
        Guid ShowId,
        string Show,
        string Title,
        string? Intro,
        string Author,
        Guid SoundId,
        Guid? VersionId,
        int? DurationMs,
        byte[]? Peaks,
        DateOnly Date,
        TimeOnly Time,
        string Mode,
        int ToleranceMinutes,
        Guid? SlotId,
        string Status,
        string? Outcome,
        string? RejectionReason,
        bool CanApprove,
        bool CanEdit,
        AlertView? Alert);

    /// <summary>
    /// Où en est un changement de dernière minute (STU-05). <paramref name="TooLate"/> : l'ancien son est passé.
    /// </summary>
    public sealed record AlertView(
        Guid Id, string Change, string Label, TimeOnly At, bool AppliedH24, bool AppliedStudio, bool Seen,
        bool TooLate);

    public static AlertView ToView(StudioAlertState state, StationClock clock) => new(
        state.Alert.Id, state.Alert.Change, state.Alert.Label, Local(clock, state.Alert.DueAt).Time,
        state.Alert.AppliedH24At is not null, state.Alert.AppliedStudioAt is not null, state.Alert.SeenAt is not null,
        state.TooLate);

    public sealed record ApproveRequest(Guid VersionId);

    public sealed record RejectRequest(string Reason);

    public sealed record SlotRequest(
        DayOfWeek[] Days, TimeOnly Time, int ToleranceMinutes = SegmentRules.DefaultToleranceMinutes,
        string Mode = PlayoutMode.Soft);

    public sealed record SlotView(
        Guid Id,
        Guid ShowId,
        IReadOnlyList<DayOfWeek> Days,
        TimeOnly Time,
        int ToleranceMinutes,
        string Mode,
        IReadOnlyList<DateOnly> Next,
        Guid? FallbackSoundId,
        string? Fallback);

    /// <summary>Nul : pas de secours, la musique continue.</summary>
    public sealed record FallbackRequest(Guid? SoundId = null);

    public sealed record PolicyView(Guid UserId, string? ReviewMode, bool CanApprove);

    public sealed record PoliciesRequest(PolicyView[] Policies);

    public static SegmentActor Actor(HttpContext context)
    {
        var user = context.Features.GetRequiredFeature<SignedInUser>();
        return new(user.UserId, user.Rights);
    }

    public static IResult ToProblem(string code) => ApiErrors.Problem(
        code switch
        {
            SegmentErrors.NotFound or PlayoutErrors.NotFound => StatusCodes.Status404NotFound,
            SegmentErrors.Forbidden or SegmentErrors.StrictForbidden or SegmentErrors.SelfApproval =>
                StatusCodes.Status403Forbidden,
            SegmentErrors.Conflict or SegmentErrors.SameSound or SegmentErrors.Changed or SegmentErrors.Closed
                or SegmentErrors.ShowInactive or SegmentErrors.SoundExpired
                or PlayoutErrors.AlreadyStarted => StatusCodes.Status409Conflict,
            PlayoutErrors.Unreachable => StatusCodes.Status503ServiceUnavailable,
            _ => StatusCodes.Status400BadRequest,
        },
        code);

    public static void MapSegments(this IEndpointRouteBuilder routes)
    {
        MapPlacement(routes.MapGroup("/api/segments"));
        MapSlots(routes);
        MapPolicies(routes);
    }

    private static void MapPlacement(RouteGroupBuilder segments)
    {
        segments.MapGet("", async (
            HttpContext context,
            PortalDbContext db,
            SegmentService service,
            StudioAlerts alerts,
            TimeProvider time,
            CancellationToken cancellationToken) =>
            await ListAsync(Actor(context), db, service, alerts, time, cancellationToken)).RequireActiveAccount();

        segments.MapPost("/check", async (
            SegmentRequest request,
            Guid? segmentId,
            HttpContext context,
            PortalDbContext db,
            SegmentService service,
            TimeProvider time,
            CancellationToken cancellationToken) =>
        {
            var (error, check) = await service.CheckAsync(Actor(context), request, segmentId, cancellationToken);
            if (check is null)
            {
                return ToProblem(error!);
            }

            var clock = await ClockAsync(db, time, cancellationToken);
            var due = Local(clock, check.DueAt);
            return Results.Ok(new CheckView(
                due.Date,
                due.Time,
                check.Adjustment == LocalTimeAdjustment.ShiftedAfterGap,
                check.Adjustment == LocalTimeAdjustment.FirstOfRepeated,
                [.. check.Conflicts.Select(c => new ConflictView(
                    c.Label, Local(clock, c.Start).Date, Local(clock, c.Start).Time,
                    (int)c.Duration.TotalMilliseconds))],
                [.. check.FreeTimes.Select(free => Local(clock, free))]));
        }).RequireActiveAccount();

        segments.MapPost("", async (
            SegmentRequest request, HttpContext context, SegmentService service,
            CancellationToken cancellationToken) =>
            await RunAsync(async () =>
            {
                var (error, segment) = await service.CreateAsync(Actor(context), request, cancellationToken);
                return segment is null
                    ? ToProblem(error!)
                    : Results.Json(new { id = segment.Id }, statusCode: StatusCodes.Status201Created);
            })).RequireActiveAccount();

        segments.MapPut("/{id:guid}", async (
            Guid id, SegmentRequest request, HttpContext context, SegmentService service,
            CancellationToken cancellationToken) =>
            await RunAsync(async () =>
            {
                var (error, segment) = await service.UpdateAsync(Actor(context), id, request, cancellationToken);
                return segment is null ? ToProblem(error!) : Results.NoContent();
            })).RequireActiveAccount();

        segments.MapPost("/{id:guid}/approve", async (
            Guid id, ApproveRequest request, HttpContext context, SegmentService service,
            CancellationToken cancellationToken) =>
            await RunAsync(async () => Done(
                await service.ApproveAsync(Actor(context), id, request.VersionId, cancellationToken))))
            .RequireActiveAccount();

        segments.MapPost("/{id:guid}/reject", async (
            Guid id, RejectRequest request, HttpContext context, SegmentService service,
            CancellationToken cancellationToken) =>
            await RunAsync(async () => Done(
                await service.RejectAsync(Actor(context), id, request.Reason, cancellationToken))))
            .RequireActiveAccount();

        segments.MapPost("/{id:guid}/withdraw", async (
            Guid id, HttpContext context, SegmentService service, CancellationToken cancellationToken) =>
            await RunAsync(async () => Done(
                await service.WithdrawAsync(Actor(context), id, cancellationToken))))
            .RequireActiveAccount();
    }

    private static void MapSlots(IEndpointRouteBuilder routes)
    {
        routes.MapGet("/api/slots", async (
            HttpContext context,
            PortalDbContext db,
            TimeProvider time,
            CancellationToken cancellationToken) =>
        {
            var rights = context.Features.GetRequiredFeature<SignedInUser>().Rights;
            var clock = await ClockAsync(db, time, cancellationToken);
            var slots = await db.SegmentSlots.AsNoTracking().OrderBy(s => s.Time).ThenBy(s => s.Id)
                .ToListAsync(cancellationToken);
            var fallbacks = await db.AudioVersions.AsNoTracking()
                .Where(v => db.SegmentSlots.Any(s => s.FallbackVersionId == v.Id))
                .Join(db.AudioAssets, v => v.AssetId, a => a.Id, (v, a) => new { v.Id, Sound = a.Id, a.Title })
                .ToDictionaryAsync(v => v.Id, cancellationToken);
            return slots.Where(s => rights.CanSeeShow(s.ShowId)).Select(s => new SlotView(
                s.Id, s.ShowId, [.. s.DayList()], s.Time, s.ToleranceMinutes, s.Mode,
                [.. new WeeklyRecurrence(s.DayList(), s.Time)
                    .Occurrences(clock, clock.UtcNow, clock.UtcNow.AddDays(60))
                    .Take(NextOccurrences)
                    .Select(o => o.Date)],
                s.FallbackVersionId is { } key && fallbacks.TryGetValue(key, out var found) ? found.Sound : null,
                s.FallbackVersionId is { } id && fallbacks.TryGetValue(id, out var sound) ? sound.Title : null));
        }).RequireActiveAccount();

        // La version choisie est figée : un fichier remplacé ensuite ne part pas sans un nouveau choix.
        routes.MapPut("/api/slots/{id:guid}/fallback", async (
            Guid id,
            FallbackRequest request,
            PortalDbContext db,
            AuditLog audit,
            CancellationToken cancellationToken) =>
        {
            if (await db.SegmentSlots.SingleOrDefaultAsync(s => s.Id == id, cancellationToken) is not { } slot)
            {
                return ToProblem(SegmentErrors.NotFound);
            }

            Guid? versionId = null;
            if (request.SoundId is { } soundId)
            {
                var sound = await db.AudioAssets.SingleOrDefaultAsync(
                    a => a.Id == soundId && a.ShowId == slot.ShowId, cancellationToken);
                if (sound is null)
                {
                    return ToProblem(SegmentErrors.NotFound);
                }

                if (sound is not { Status: AudioStatus.Ready, CurrentVersionId: not null })
                {
                    return ToProblem(SegmentErrors.SoundNotReady);
                }

                versionId = sound.CurrentVersionId;
            }

            if (versionId != slot.FallbackVersionId)
            {
                var name = await db.Shows.IgnoreQueryFilters().Where(s => s.Id == slot.ShowId)
                    .Select(s => s.Name).SingleAsync(cancellationToken);
                audit.Add(
                    slot.StationId, AuditActions.SlotFallbackChanged, "slot", slot.Id, name,
                    new { slot.FallbackVersionId }, new { FallbackVersionId = versionId });
                slot.FallbackVersionId = versionId;
                await db.SaveChangesAsync(cancellationToken);
            }

            return Results.NoContent();
        }).RequireAccess(PortalAction.PublishSchedule, AccessLevel.Write);

        routes.MapPost("/api/shows/{id:guid}/slots", async (
            Guid id,
            SlotRequest request,
            PortalDbContext db,
            AuditLog audit,
            CancellationToken cancellationToken) =>
        {
            if (await db.Shows.SingleOrDefaultAsync(s => s.Id == id, cancellationToken) is not { } show)
            {
                return ToProblem(SegmentErrors.NotFound);
            }

            if (request.Days.Length == 0 || request.Mode is not (PlayoutMode.Soft or PlayoutMode.Strict)
                || request.ToleranceMinutes is < 1 or > SegmentRules.MaxToleranceMinutes)
            {
                return ToProblem(SegmentErrors.Invalid);
            }

            var slot = new SegmentSlot
            {
                StationId = show.StationId,
                ShowId = show.Id,
                Days = SegmentSlot.Mask(request.Days),
                Time = new TimeOnly(request.Time.Hour, request.Time.Minute),
                ToleranceMinutes = request.ToleranceMinutes,
                Mode = request.Mode,
            };
            db.SegmentSlots.Add(slot);
            audit.Add(show.StationId, AuditActions.SlotCreated, "slot", slot.Id, show.Name, after: Snapshot(slot));
            await db.SaveChangesAsync(cancellationToken);
            return Results.Json(new { id = slot.Id }, statusCode: StatusCodes.Status201Created);
        }).RequireAccess(PortalAction.PublishSchedule, AccessLevel.Write);

        // Corbeille : les passages déjà placés gardent leur heure et leur trace.
        routes.MapDelete("/api/slots/{id:guid}", async (
            Guid id,
            PortalDbContext db,
            AuditLog audit,
            TimeProvider time,
            CancellationToken cancellationToken) =>
        {
            if (await db.SegmentSlots.SingleOrDefaultAsync(s => s.Id == id, cancellationToken) is not { } slot)
            {
                return ToProblem(SegmentErrors.NotFound);
            }

            slot.DeletedAt = time.GetUtcNow();
            var name = await db.Shows.IgnoreQueryFilters().Where(s => s.Id == slot.ShowId).Select(s => s.Name)
                .SingleAsync(cancellationToken);
            audit.Add(slot.StationId, AuditActions.SlotRemoved, "slot", slot.Id, name, before: Snapshot(slot));
            await db.SaveChangesAsync(cancellationToken);
            return Results.NoContent();
        }).RequireAccess(PortalAction.PublishSchedule, AccessLevel.Write);
    }

    private static void MapPolicies(IEndpointRouteBuilder routes)
    {
        routes.MapGet("/api/shows/{id:guid}/policies", async (
            Guid id, PortalDbContext db, CancellationToken cancellationToken) =>
            await db.ShowMemberPolicies.Where(p => p.ShowId == id)
                .Select(p => new PolicyView(p.UserId, p.ReviewMode, p.CanApprove))
                .ToListAsync(cancellationToken)).RequireAccess(PortalAction.ManageSettings, AccessLevel.Write);

        // Déléguer la validation donne un droit : même protection que la gestion des comptes.
        routes.MapPut("/api/shows/{id:guid}/policies", async (
            Guid id,
            PoliciesRequest request,
            PortalDbContext db,
            AuditLog audit,
            CancellationToken cancellationToken) =>
        {
            if (await db.Shows.SingleOrDefaultAsync(s => s.Id == id, cancellationToken) is not { } show)
            {
                return ToProblem(SegmentErrors.NotFound);
            }

            var users = request.Policies.Select(p => p.UserId).ToList();
            if (users.Count > MaxPolicies || users.Distinct().Count() != users.Count
                || request.Policies.Any(p => p.ReviewMode is not null && !ReviewMode.IsKnown(p.ReviewMode))
                || await db.Users.CountAsync(u => users.Contains(u.Id), cancellationToken) != users.Count)
            {
                return ToProblem(SegmentErrors.Invalid);
            }

            var existing = await db.ShowMemberPolicies.Where(p => p.ShowId == id).ToListAsync(cancellationToken);
            var before = Views(existing);
            var wanted = request.Policies.Where(p => p.ReviewMode is not null || p.CanApprove)
                .ToDictionary(p => p.UserId);
            db.ShowMemberPolicies.RemoveRange(existing.Where(p => !wanted.ContainsKey(p.UserId)));
            existing.RemoveAll(p => !wanted.ContainsKey(p.UserId));
            foreach (var policy in wanted.Values)
            {
                var entity = existing.Find(p => p.UserId == policy.UserId);
                if (entity is null)
                {
                    entity = new ShowMemberPolicy { StationId = show.StationId, ShowId = id, UserId = policy.UserId };
                    db.ShowMemberPolicies.Add(entity);
                    existing.Add(entity);
                }

                entity.ReviewMode = policy.ReviewMode;
                entity.CanApprove = policy.CanApprove;
            }

            var after = Views(existing);
            if (!before.SequenceEqual(after))
            {
                audit.Add(show.StationId, AuditActions.ShowPolicyChanged, "show", show.Id, show.Name, before, after);
                await db.SaveChangesAsync(cancellationToken);
            }

            return Results.NoContent();
        }).RequireAccess(PortalAction.ManageSettings, AccessLevel.Write).RequireRecentCode();
    }

    private static PolicyView[] Views(IEnumerable<ShowMemberPolicy> policies) =>
        [.. policies.OrderBy(p => p.UserId).Select(p => new PolicyView(p.UserId, p.ReviewMode, p.CanApprove))];

    private static object Snapshot(SegmentSlot slot) =>
        new { slot.ShowId, Days = slot.DayList().ToArray(), slot.Time, slot.ToleranceMinutes, slot.Mode };

    private static async Task<List<SegmentView>> ListAsync(
        SegmentActor actor,
        PortalDbContext db,
        SegmentService service,
        StudioAlerts studioAlerts,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var shows = await db.Shows.IgnoreQueryFilters().ToDictionaryAsync(s => s.Id, cancellationToken);
        var delegated = await db.ShowMemberPolicies.Where(p => p.UserId == actor.UserId && p.CanApprove)
            .ToDictionaryAsync(p => p.ShowId, cancellationToken);
        var approves = shows.Keys
            .Where(id => SegmentService.CanApprove(actor, id, delegated.GetValueOrDefault(id)))
            .ToList();
        var seesAll = shows.Keys
            .Where(id => approves.Contains(id)
                || actor.Rights.Allows(PortalAction.ViewOthersSegments, AccessLevel.Write, id))
            .ToList();
        var deposits = shows.Keys
            .Where(id => actor.Rights.Allows(PortalAction.SubmitSegments, AccessLevel.Write, id))
            .ToList();
        var since = time.GetUtcNow() - _history;
        var segments = await db.Segments.AsNoTracking()
            .Where(s => s.WindowEnd > since
                && (seesAll.Contains(s.ShowId) || (s.AuthorId == actor.UserId && deposits.Contains(s.ShowId))))
            .OrderBy(s => s.DueAt).ThenBy(s => s.Id)
            .Take(MaxListed)
            .ToListAsync(cancellationToken);
        if (segments.Count == 0)
        {
            return [];
        }

        var soundIds = segments.Select(s => s.AudioAssetId).Distinct().ToList();
        var sounds = await db.AudioAssets.IgnoreQueryFilters().AsNoTracking()
            .Where(a => soundIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, cancellationToken);
        var versionIds = segments
            .Select(s => s.ApprovedVersionId ?? sounds[s.AudioAssetId].CurrentVersionId)
            .OfType<Guid>().Distinct().ToList();
        var versions = await db.AudioVersions.AsNoTracking()
            .Where(v => versionIds.Contains(v.Id))
            .ToDictionaryAsync(v => v.Id, cancellationToken);
        var authorIds = segments.Select(s => s.AuthorId).Distinct().ToList();
        var authors = await db.Users.IgnoreQueryFilters()
            .Where(u => authorIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.Name, cancellationToken);
        var itemIds = segments.Select(s => s.PlayoutItemId).OfType<Guid>().ToList();
        var items = await db.PlayoutItems.Where(i => itemIds.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id, i => i.Status, cancellationToken);
        var clock = await ClockAsync(db, time, cancellationToken);

        // La dernière alerte de chaque chronique ; « trop tard » reste vrai pour toutes les précédentes.
        var segmentIds = segments.Select(s => (Guid?)s.Id).ToList();
        var alerts = (await studioAlerts.JudgeAsync(
                await db.StudioAlerts.AsNoTracking().Where(a => segmentIds.Contains(a.SegmentId))
                    .ToListAsync(cancellationToken),
                cancellationToken))
            .GroupBy(s => s.Alert.SegmentId!.Value)
            .ToDictionary(
                group => group.Key,
                group => group.MaxBy(s => s.Alert.Revision)! with { TooLate = group.Any(s => s.TooLate) });

        List<SegmentView> views = [];
        foreach (var segment in segments)
        {
            var item = segment.PlayoutItemId is { } itemId ? items[itemId] : null;
            var outcome = item switch
            {
                PlayoutStatus.Aired or PlayoutStatus.Partial or PlayoutStatus.Missed => item,
                null when segment.WindowEnd <= clock.UtcNow
                    && segment.Status is SegmentStatus.Submitted or SegmentStatus.Approved => "not_sent",
                _ => null,
            };
            var versionId = segment.ApprovedVersionId ?? sounds[segment.AudioAssetId].CurrentVersionId;
            var version = versionId is { } key ? versions[key] : null;
            var due = Local(clock, segment.DueAt);
            views.Add(new SegmentView(
                segment.Id,
                segment.ShowId,
                shows[segment.ShowId].Name,
                segment.Title,
                segment.Intro,
                authors[segment.AuthorId],
                segment.AudioAssetId,
                versionId,
                version?.DurationMs,
                version?.Peaks,
                due.Date,
                due.Time,
                segment.Mode,
                (int)(segment.WindowEnd - segment.DueAt).TotalMinutes,
                segment.SlotId,
                segment.Status,
                outcome,
                segment.RejectionReason,
                approves.Contains(segment.ShowId),
                outcome is null && segment.Status != SegmentStatus.Withdrawn
                    && await service.CanEditAsync(actor, segment, cancellationToken),
                alerts.TryGetValue(segment.Id, out var alert) ? ToView(alert, clock) : null));
        }

        return views;
    }

    internal static async Task<StationClock> ClockAsync(
        PortalDbContext db, TimeProvider time, CancellationToken cancellationToken) =>
        StationClock.TryCreate(
            await db.Stations.Select(s => s.TimeZone).SingleAsync(cancellationToken), time)!;

    internal static LocalTimeView Local(StationClock clock, DateTimeOffset instant)
    {
        var local = clock.ToLocal(instant).DateTime;
        return new(DateOnly.FromDateTime(local), TimeOnly.FromDateTime(local));
    }

    private static async Task<IResult> RunAsync(Func<Task<IResult>> action)
    {
        try
        {
            return await action();
        }
        catch (PlayoutException exception)
        {
            return ToProblem(exception.Code);
        }
    }

    private static IResult Done(string? error) => error is null ? Results.NoContent() : ToProblem(error);
}
