using AzuraPortail.Core;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Segments;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Notifications;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Segments;

/// <summary>La personne qui agit, avec ses droits du moment.</summary>
public sealed record SegmentActor(Guid UserId, EffectiveRights Rights);

/// <summary>Placement demandé, en heure de la station.</summary>
public sealed record SegmentRequest(
    Guid ShowId,
    Guid SoundId,
    DateOnly Date,
    TimeOnly Time,
    string Mode = PlayoutMode.Soft,
    Guid? SlotId = null,
    int? ToleranceMinutes = null,
    string? Title = null,
    string? Intro = null,
    bool AcceptConflict = false);

public sealed record SegmentCheck(
    DateTimeOffset DueAt,
    LocalTimeAdjustment Adjustment,
    IReadOnlyList<BusyTime> Conflicts,
    IReadOnlyList<DateTimeOffset> FreeTimes);

public sealed record SegmentResult<T>(string? Error, T? Value)
{
    public static SegmentResult<T> Fail(string error) => new(error, default);

    public static SegmentResult<T> Ok(T value) => new(null, value);
}

/// <summary>
/// Placement et validation des chroniques (CHR-02, CHR-03). Chaque écriture prend le verrou du plan : un
/// envoi en cours ne peut pas publier ce qui vient d'être retiré. Les refus du plan lèvent
/// <see cref="PlayoutException"/>.
/// </summary>
public sealed class SegmentService(
    PortalDbContext db,
    PlayoutPlan plan,
    StudioAlerts alerts,
    AuditLog audit,
    NotificationService notifications,
    TimeProvider timeProvider)
{
    /// <summary>Marge de recherche des passages voisins : le plus long son fait 3 h.</summary>
    private static readonly TimeSpan _around = TimeSpan.FromDays(1);

    /// <summary>Validation par le rôle, ou déléguée à un animateur de l'émission.</summary>
    public static bool CanApprove(SegmentActor actor, Guid showId, ShowMemberPolicy? policy) =>
        actor.Rights.Allows(PortalAction.ApproveSegments, AccessLevel.Write, showId)
        || (policy is { CanApprove: true } && actor.Rights.Allows(
            PortalAction.ApproveSegments, AccessLevel.Write, showId, AccessCondition.ApprovalDelegated));

    /// <summary>L'heure stricte est réservée aux responsables d'antenne et aux admins.</summary>
    public static bool CanPlaceStrict(SegmentActor actor, Guid showId) =>
        actor.Rights.Allows(PortalAction.ApproveSegments, AccessLevel.Write, showId);

    private static bool CanDeposit(SegmentActor actor, Guid showId) =>
        actor.Rights.Allows(PortalAction.SubmitSegments, AccessLevel.Write, showId);

    private sealed record Placement(
        Show Show, AudioAsset Sound, DateTimeOffset DueAt, DateTimeOffset WindowEnd, string Mode,
        LocalTimeAdjustment Adjustment);

    public async Task<SegmentResult<SegmentCheck>> CheckAsync(
        SegmentActor actor, SegmentRequest request, Guid? segmentId, CancellationToken cancellationToken)
    {
        var existing = segmentId is null
            ? null
            : await db.Segments.AsNoTracking().SingleOrDefaultAsync(s => s.Id == segmentId, cancellationToken);
        // Écarter un passage du contrôle demande de pouvoir le modifier.
        if (segmentId is not null && (existing is null || existing.ShowId != request.ShowId
            || !await CanEditAsync(actor, existing, cancellationToken)))
        {
            return SegmentResult<SegmentCheck>.Fail(SegmentErrors.NotFound);
        }

        var (error, placement) = await PrepareAsync(actor, request, existing, cancellationToken);
        if (placement is null)
        {
            return SegmentResult<SegmentCheck>.Fail(error!);
        }

        var duration = TimeSpan.FromMilliseconds(placement.Sound.DurationMs!.Value);
        var busy = await BusyAsync(placement, segmentId, cancellationToken);
        var conflicts = SegmentRules.Conflicts(busy, placement.DueAt, duration);
        return SegmentResult<SegmentCheck>.Ok(new(
            placement.DueAt,
            placement.Adjustment,
            [.. conflicts.Select(c => IsVisible(actor, c) ? c : c with { Label = null })],
            conflicts.Count == 0
                ? []
                : SegmentRules.FreeTimes(busy, placement.DueAt, duration, timeProvider.GetUtcNow())));
    }

    public async Task<SegmentResult<Segment>> CreateAsync(
        SegmentActor actor, SegmentRequest request, CancellationToken cancellationToken)
    {
        await using var scope = await LockAsync(cancellationToken);
        var (error, placement) = await PrepareAsync(actor, request, null, cancellationToken);
        if (placement is null)
        {
            return SegmentResult<Segment>.Fail(error!);
        }

        if (await OverlapsItselfAsync(placement, null, cancellationToken))
        {
            return SegmentResult<Segment>.Fail(SegmentErrors.SameSound);
        }

        if (!request.AcceptConflict && await HasConflictAsync(placement, null, cancellationToken))
        {
            return SegmentResult<Segment>.Fail(SegmentErrors.Conflict);
        }

        var segment = new Segment
        {
            StationId = placement.Show.StationId,
            ShowId = placement.Show.Id,
            AuthorId = actor.UserId,
            SubmittedById = actor.UserId,
            AudioAssetId = placement.Sound.Id,
            Title = TitleOf(request, placement.Sound),
            Intro = Clean(request.Intro),
            DueAt = placement.DueAt,
            WindowEnd = placement.WindowEnd,
            Mode = placement.Mode,
            SlotId = request.SlotId,
        };
        db.Segments.Add(segment);
        await SubmitAsync(actor, segment, placement.Show, placement.Sound, true, cancellationToken);
        Log(AuditActions.SegmentSubmitted, segment, after: Snapshot(segment));
        await scope.CommitAsync(cancellationToken);
        return SegmentResult<Segment>.Ok(segment);
    }

    public async Task<SegmentResult<Segment>> UpdateAsync(
        SegmentActor actor, Guid id, SegmentRequest request, CancellationToken cancellationToken)
    {
        await using var scope = await LockAsync(cancellationToken);
        var segment = await db.Segments.SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (segment is null || !await CanEditAsync(actor, segment, cancellationToken))
        {
            return SegmentResult<Segment>.Fail(SegmentErrors.NotFound);
        }

        if (segment.ShowId != request.ShowId)
        {
            return SegmentResult<Segment>.Fail(SegmentErrors.Invalid);
        }

        if (await IsClosedAsync(segment, cancellationToken))
        {
            return SegmentResult<Segment>.Fail(SegmentErrors.Closed);
        }

        var (error, placement) = await PrepareAsync(actor, request, segment, cancellationToken);
        if (placement is null)
        {
            return SegmentResult<Segment>.Fail(error!);
        }

        var moved = placement.DueAt != segment.DueAt || placement.WindowEnd != segment.WindowEnd
            || placement.Mode != segment.Mode;
        var changed = placement.Sound.Id != segment.AudioAssetId || Clean(request.Intro) != segment.Intro;
        if ((moved || placement.Sound.Id != segment.AudioAssetId)
            && await OverlapsItselfAsync(placement, segment.Id, cancellationToken))
        {
            return SegmentResult<Segment>.Fail(SegmentErrors.SameSound);
        }

        if ((moved || placement.Sound.Id != segment.AudioAssetId) && !request.AcceptConflict
            && await HasConflictAsync(placement, segment.Id, cancellationToken))
        {
            return SegmentResult<Segment>.Fail(SegmentErrors.Conflict);
        }

        var before = Snapshot(segment);
        segment.AudioAssetId = placement.Sound.Id;
        segment.Title = TitleOf(request, placement.Sound);
        segment.Intro = Clean(request.Intro);
        segment.DueAt = placement.DueAt;
        segment.WindowEnd = placement.WindowEnd;
        segment.Mode = placement.Mode;
        segment.SlotId = request.SlotId;

        // Nouvelle heure : l'ancienne ne doit plus partir, même si l'envoi suivant échoue.
        if (moved)
        {
            await WithdrawItemAsync(segment, cancellationToken);
        }

        if (changed || segment.Status is SegmentStatus.Rejected or SegmentStatus.Expired)
        {
            await ContentChangedAsync(actor, segment, placement.Show, placement.Sound, cancellationToken);
        }
        else if (moved && segment.Status == SegmentStatus.Scheduled)
        {
            segment.Status = SegmentStatus.Approved;
        }

        if (Snapshot(segment) != before)
        {
            Log(AuditActions.SegmentUpdated, segment, before, Snapshot(segment));
        }

        await scope.CommitAsync(cancellationToken);
        return SegmentResult<Segment>.Ok(segment);
    }

    /// <summary><paramref name="versionId"/> : la version écoutée. Changée depuis : rien n'est validé.</summary>
    public async Task<string?> ApproveAsync(
        SegmentActor actor, Guid id, Guid versionId, CancellationToken cancellationToken)
    {
        await using var scope = await LockAsync(cancellationToken);
        var (error, segment, sound) = await ToDecideAsync(actor, id, cancellationToken);
        if (segment is null)
        {
            return error;
        }

        var isOwn = segment.AuthorId == actor.UserId || segment.SubmittedById == actor.UserId
            || sound!.OwnerId == actor.UserId
            // Qui a monté la version écoutée ne la valide pas non plus (CHR-09).
            || await db.AudioVersions.AnyAsync(
                v => v.Id == sound.CurrentVersionId
                    && db.MontageTasks.Any(t => t.Id == v.MontageTaskId && t.EditorId == actor.UserId),
                cancellationToken);
        if (isOwn && !actor.Rights.IsAdmin)
        {
            return SegmentErrors.SelfApproval;
        }

        if (SegmentRules.IsExpiredFor(segment.DueAt, segment.Mode, sound!.ExpiresAt))
        {
            return SegmentErrors.SoundExpired;
        }

        if (sound.CurrentVersionId != versionId)
        {
            return SegmentErrors.Changed;
        }

        if (segment.WindowEnd <= timeProvider.GetUtcNow())
        {
            return SegmentErrors.Past;
        }

        segment.Status = SegmentStatus.Approved;
        segment.ApprovedVersionId = versionId;
        Decide(actor, segment);
        Log(AuditActions.SegmentApproved, segment, after: new { SelfApproved = isOwn });
        await NotifyAuthorAsync(actor, segment, NotificationType.SegmentApproved, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return null;
    }

    public async Task<string?> RejectAsync(
        SegmentActor actor, Guid id, string reason, CancellationToken cancellationToken)
    {
        reason = reason.Trim();
        if (reason.Length is 0 or > SegmentRules.MaxReasonLength)
        {
            return SegmentErrors.ReasonRequired;
        }

        await using var scope = await LockAsync(cancellationToken);
        var (error, segment, _) = await ToDecideAsync(actor, id, cancellationToken);
        if (segment is null)
        {
            return error;
        }

        segment.Status = SegmentStatus.Rejected;
        segment.RejectionReason = reason;
        Decide(actor, segment);
        Log(AuditActions.SegmentRejected, segment, after: new { Reason = reason });
        await WithdrawVoiceTracksAsync(segment, cancellationToken);
        await NotifyAuthorAsync(actor, segment, NotificationType.SegmentRejected, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>L'auteur retire sa chronique, ou un responsable un son déjà validé.</summary>
    public async Task<string?> WithdrawAsync(SegmentActor actor, Guid id, CancellationToken cancellationToken)
    {
        await using var scope = await LockAsync(cancellationToken);
        var segment = await db.Segments.SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (segment is null || !await CanEditAsync(actor, segment, cancellationToken))
        {
            return SegmentErrors.NotFound;
        }

        if (await IsClosedAsync(segment, cancellationToken))
        {
            return SegmentErrors.Closed;
        }

        await RemoveAsync(actor, segment, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>La version retenue d'un son a changé : ses passages à venir sont revalidés ou renvoyés.</summary>
    public async Task SoundChangedAsync(SegmentActor actor, AudioAsset sound, CancellationToken cancellationToken)
    {
        await using var scope = await LockAsync(cancellationToken);
        foreach (var segment in await UpcomingAsync(sound.Id, cancellationToken))
        {
            if (segment.Status is SegmentStatus.Rejected or SegmentStatus.Expired)
            {
                continue;
            }

            var show = await db.Shows.IgnoreQueryFilters()
                .SingleAsync(s => s.Id == segment.ShowId, cancellationToken);
            await ContentChangedAsync(actor, segment, show, sound, cancellationToken);
        }

        await scope.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// L'expiration d'un son a changé (CHR-04). Périmé à l'heure prévue : le passage quitte le plan. Sinon, la
    /// fenêtre de départ est refaite à l'envoi suivant. Un passage déjà parti reste tel quel.
    /// </summary>
    public async Task ExpiryChangedAsync(SegmentActor actor, AudioAsset sound, CancellationToken cancellationToken)
    {
        await using var scope = await LockAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        foreach (var segment in await UpcomingAsync(sound.Id, cancellationToken))
        {
            if (segment.Status is SegmentStatus.Rejected or SegmentStatus.Expired)
            {
                continue;
            }

            try
            {
                if (SegmentRules.IsExpiredFor(segment.DueAt, segment.Mode, sound.ExpiresAt) || sound.ExpiresAt <= now)
                {
                    await ExpireAsync(segment, cancellationToken);
                }
                else if (segment.PlayoutItemId is { } itemId
                    && await db.PlayoutItems.Where(i => i.Id == itemId).Select(i => i.WindowEnd)
                        .SingleAsync(cancellationToken) != SegmentRules.LastStart(segment.WindowEnd, sound.ExpiresAt))
                {
                    await WithdrawItemAsync(segment, cancellationToken);
                    segment.Status = SegmentStatus.Approved;
                }
            }
            catch (PlayoutException exception) when (exception.Code == PlayoutErrors.AlreadyStarted)
            {
                // Déjà remis à la diffusion : rien ne coupe l'antenne.
            }
        }

        await scope.CommitAsync(cancellationToken);
    }

    /// <summary>Le passage ne partira pas : son périmé. L'auteur est prévenu.</summary>
    public async Task ExpireAsync(Segment segment, CancellationToken cancellationToken)
    {
        await WithdrawItemAsync(segment, cancellationToken);
        segment.Status = SegmentStatus.Expired;
        Log(AuditActions.SegmentExpired, segment);
        await NotifyAuthorAsync(null, segment, NotificationType.SegmentExpired, cancellationToken);
    }

    /// <summary>Son mis à la corbeille : ses passages à venir sont retirés.</summary>
    public async Task SoundRemovedAsync(SegmentActor actor, Guid soundId, CancellationToken cancellationToken)
    {
        await using var scope = await LockAsync(cancellationToken);
        foreach (var segment in await UpcomingAsync(soundId, cancellationToken))
        {
            await RemoveAsync(actor, segment, cancellationToken);
        }

        await scope.CommitAsync(cancellationToken);
    }

    /// <summary>Auteur encore autorisé à déposer, ou responsable.</summary>
    public async Task<bool> CanEditAsync(SegmentActor actor, Segment segment, CancellationToken cancellationToken) =>
        (segment.AuthorId == actor.UserId && CanDeposit(actor, segment.ShowId))
        || CanApprove(actor, segment.ShowId, await PolicyAsync(segment.ShowId, actor.UserId, cancellationToken));

    private async Task<bool> IsClosedAsync(Segment segment, CancellationToken cancellationToken)
    {
        if (segment.Status == SegmentStatus.Withdrawn)
        {
            return true;
        }

        if (segment.PlayoutItemId is { } itemId)
        {
            var status = await db.PlayoutItems.Where(i => i.Id == itemId).Select(i => i.Status)
                .SingleAsync(cancellationToken);
            return status is not (PlayoutStatus.Planned or PlayoutStatus.Synced);
        }

        // Refusée : encore corrigeable, avec une nouvelle heure s'il le faut.
        return segment.Status != SegmentStatus.Rejected && segment.WindowEnd <= timeProvider.GetUtcNow();
    }

    private async Task<List<Segment>> UpcomingAsync(Guid soundId, CancellationToken cancellationToken)
    {
        var segments = await db.Segments
            .Where(s => s.AudioAssetId == soundId && s.Status != SegmentStatus.Withdrawn)
            .OrderBy(s => s.DueAt)
            .ToListAsync(cancellationToken);
        List<Segment> upcoming = [];
        foreach (var segment in segments)
        {
            if (!await IsClosedAsync(segment, cancellationToken))
            {
                upcoming.Add(segment);
            }
        }

        return upcoming;
    }

    private async Task RemoveAsync(SegmentActor actor, Segment segment, CancellationToken cancellationToken)
    {
        await WithdrawItemAsync(segment, cancellationToken);
        segment.Status = SegmentStatus.Withdrawn;
        Log(AuditActions.SegmentWithdrawn, segment);
        await NotifyAuthorAsync(actor, segment, NotificationType.SegmentWithdrawn, cancellationToken);
    }

    /// <summary>
    /// Mode responsable : la validation tombe et le passage quitte le plan. Mode direct : la nouvelle version
    /// remplace l'ancienne à l'envoi suivant, qui reste en place tant que la nouvelle n'est pas prête.
    /// </summary>
    private async Task ContentChangedAsync(
        SegmentActor actor, Segment segment, Show show, AudioAsset sound, CancellationToken cancellationToken)
    {
        var wasApproved = segment.Status is SegmentStatus.Approved or SegmentStatus.Scheduled;
        var alreadyWaiting = segment.Status == SegmentStatus.Submitted;
        segment.SubmittedById = actor.UserId;
        segment.RejectionReason = null;
        var policy = await PolicyAsync(show.Id, actor.UserId, cancellationToken);
        if (SegmentRules.ReviewModeFor(show.ReviewMode, policy) == ReviewMode.Review)
        {
            await WithdrawItemAsync(segment, cancellationToken);
            if (wasApproved)
            {
                Log(AuditActions.SegmentInvalidated, segment);
                await NotifyAuthorAsync(actor, segment, NotificationType.SegmentInvalidated, cancellationToken);
            }
        }
        else if (segment.PlayoutItemId is not null && segment.DueAt <= timeProvider.GetUtcNow())
        {
            throw new PlayoutException(PlayoutErrors.AlreadyStarted);
        }

        await SubmitAsync(actor, segment, show, sound, !alreadyWaiting, cancellationToken);
    }

    /// <summary>Met en attente d'un responsable, ou valide d'office en mode direct.</summary>
    private async Task SubmitAsync(
        SegmentActor actor, Segment segment, Show show, AudioAsset sound, bool notify,
        CancellationToken cancellationToken)
    {
        var policy = await PolicyAsync(show.Id, actor.UserId, cancellationToken);
        if (SegmentRules.ReviewModeFor(show.ReviewMode, policy) == ReviewMode.Direct)
        {
            segment.Status = SegmentStatus.Approved;
            segment.ApprovedVersionId = sound.CurrentVersionId;
            Decide(actor, segment);
            return;
        }

        segment.Status = SegmentStatus.Submitted;
        segment.ApprovedVersionId = null;
        segment.DecidedById = null;
        segment.DecidedAt = null;
        if (!notify)
        {
            return;
        }

        var data = await DataAsync(segment, cancellationToken);
        var delegates = await db.ShowMemberPolicies.Where(p => p.ShowId == show.Id && p.CanApprove)
            .Select(p => p.UserId).ToListAsync(cancellationToken);
        var approvers = await db.Users.Include(u => u.Grants)
            .Where(u => u.StationId == show.StationId && u.IsActive && u.Id != actor.UserId
                && u.Grants.Any(g => (g.Role == Role.Admin || g.Role == Role.StationManager
                        || (g.Role == Role.Host && delegates.Contains(u.Id)))
                    && (g.ShowId == null || g.ShowId == show.Id)))
            .ToListAsync(cancellationToken);
        foreach (var user in approvers)
        {
            await notifications.NotifyAsync(user, NotificationType.SegmentSubmitted, data, cancellationToken);
        }
    }

    private async Task<(string? Error, Segment? Segment, AudioAsset? Sound)> ToDecideAsync(
        SegmentActor actor, Guid id, CancellationToken cancellationToken)
    {
        var segment = await db.Segments.SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (segment is null || !CanApprove(
            actor, segment.ShowId, await PolicyAsync(segment.ShowId, actor.UserId, cancellationToken)))
        {
            return (SegmentErrors.NotFound, null, null);
        }

        if (segment.Status != SegmentStatus.Submitted)
        {
            return (SegmentErrors.Changed, null, null);
        }

        var sound = await db.AudioAssets.SingleAsync(a => a.Id == segment.AudioAssetId, cancellationToken);
        return (null, segment, sound);
    }

    private async Task<(string? Error, Placement? Placement)> PrepareAsync(
        SegmentActor actor, SegmentRequest request, Segment? existing, CancellationToken cancellationToken)
    {
        if (!actor.Rights.CanSeeShow(request.ShowId)
            || await db.Shows.SingleOrDefaultAsync(s => s.Id == request.ShowId, cancellationToken) is not { } show)
        {
            return (SegmentErrors.NotFound, null);
        }

        var isApprover = CanApprove(actor, show.Id, await PolicyAsync(show.Id, actor.UserId, cancellationToken));
        if (!CanDeposit(actor, show.Id) && !(existing is not null && isApprover))
        {
            return (SegmentErrors.Forbidden, null);
        }

        if (!show.IsActive)
        {
            return (SegmentErrors.ShowInactive, null);
        }

        // Le son d'un autre : seul un responsable le place, ou il est déjà sur ce passage.
        var sound = await db.AudioAssets.SingleOrDefaultAsync(a => a.Id == request.SoundId, cancellationToken);
        if (sound?.ShowId != show.Id
            || (sound.OwnerId != actor.UserId && !isApprover && existing?.AudioAssetId != sound.Id))
        {
            return (SegmentErrors.NotFound, null);
        }

        if (sound is not { Status: AudioStatus.Ready, CurrentVersionId: not null, DurationMs: not null })
        {
            return (SegmentErrors.SoundNotReady, null);
        }

        if (request.Mode is not (PlayoutMode.Soft or PlayoutMode.Strict)
            || request.Title?.Trim().Length > AudioRules.MaxTitleLength
            || request.Intro?.Trim().Length > SegmentRules.MaxIntroLength)
        {
            return (SegmentErrors.Invalid, null);
        }

        var station = await db.Stations.AsNoTracking().SingleAsync(s => s.Id == show.StationId, cancellationToken);
        var clock = StationClock.TryCreate(station.TimeZone, timeProvider)!;
        var time = new TimeOnly(request.Time.Hour, request.Time.Minute);
        var resolved = clock.Resolve(request.Date, time);
        var mode = request.Mode;
        var tolerance = request.ToleranceMinutes ?? SegmentRules.DefaultToleranceMinutes;
        var fromSlot = false;
        if (request.SlotId is { } slotId)
        {
            var slot = await db.SegmentSlots.IgnoreQueryFilters()
                .SingleOrDefaultAsync(s => s.Id == slotId && s.ShowId == show.Id, cancellationToken);
            if (slot is null || (slot.DeletedAt is not null && existing?.SlotId != slotId)
                || !slot.DayList().Contains(request.Date.DayOfWeek) || slot.Time != time)
            {
                return (SegmentErrors.Invalid, null);
            }

            // Le rendez-vous fixe la tolérance et le mode, posés par un responsable.
            (mode, tolerance, fromSlot) = (slot.Mode, slot.ToleranceMinutes, true);
        }

        if (tolerance is < 1 or > SegmentRules.MaxToleranceMinutes)
        {
            return (SegmentErrors.Invalid, null);
        }

        var windowEnd = resolved.Utc.AddMinutes(tolerance);
        var moved = existing is null || resolved.Utc != existing.DueAt || mode != existing.Mode;
        if (mode == PlayoutMode.Strict && !fromSlot && moved && !CanPlaceStrict(actor, show.Id))
        {
            return (SegmentErrors.StrictForbidden, null);
        }

        if ((moved || existing!.AudioAssetId != sound.Id || existing.Status == SegmentStatus.Expired)
            && (SegmentRules.IsExpiredFor(resolved.Utc, mode, sound.ExpiresAt)
                || sound.ExpiresAt <= timeProvider.GetUtcNow()))
        {
            return (SegmentErrors.SoundExpired, null);
        }

        if ((moved || windowEnd != existing!.WindowEnd) && resolved.Utc <= timeProvider.GetUtcNow())
        {
            return (SegmentErrors.Past, null);
        }

        return (null, new(show, sound, resolved.Utc, windowEnd, mode, resolved.Adjustment));
    }

    private async Task<bool> HasConflictAsync(Placement placement, Guid? except, CancellationToken cancellationToken) =>
        SegmentRules.Conflicts(
            await BusyAsync(placement, except, cancellationToken),
            placement.DueAt,
            TimeSpan.FromMilliseconds(placement.Sound.DurationMs!.Value)).Count > 0;

    /// <summary>
    /// Deux fois le même son à la suite : AzuraCast n'en garderait qu'une preuve (INTEGRATIONS.md). Ce refus ne
    /// se confirme pas.
    /// </summary>
    private Task<bool> OverlapsItselfAsync(Placement placement, Guid? except, CancellationToken cancellationToken)
    {
        var duration = TimeSpan.FromMilliseconds(placement.Sound.DurationMs!.Value);
        var from = placement.DueAt - duration;
        var to = placement.DueAt + duration;
        return db.Segments.AnyAsync(
            s => s.AudioAssetId == placement.Sound.Id && s.Id != except && SegmentStatus.Open.Contains(s.Status)
                && s.DueAt > from && s.DueAt < to,
            cancellationToken);
    }

    /// <summary>
    /// Les autres chroniques, validées ou non, et ce que le plan porte d'autre : écrans publicitaires et
    /// heures strictes. Les horloges musicales cèdent la place d'elles-mêmes.
    /// </summary>
    /// <summary>
    /// Le titre d'une chronique se montre à qui voit son émission ; celui d'un autre élément du plan, à qui
    /// supervise : ces sons ne sont pas encore à l'antenne.
    /// </summary>
    private static bool IsVisible(SegmentActor actor, BusyTime busy) =>
        busy.ShowId is { } showId
            ? actor.Rights.CanSeeShow(showId)
            : actor.Rights.Allows(PortalAction.PublishSchedule, AccessLevel.Write);

    private async Task<List<BusyTime>> BusyAsync(
        Placement placement, Guid? except, CancellationToken cancellationToken)
    {
        var from = placement.DueAt - _around;
        var to = placement.DueAt + _around;
        var stationId = placement.Show.StationId;
        var segments = await db.Segments.AsNoTracking()
            .Where(s => s.StationId == stationId && s.Id != except && SegmentStatus.Open.Contains(s.Status)
                && s.DueAt > from && s.DueAt < to)
            .Join(db.AudioAssets, s => s.AudioAssetId, a => a.Id, (s, a) => new { s.Title, s.DueAt, s.ShowId, a.DurationMs })
            .ToListAsync(cancellationToken);
        var items = await db.PlayoutItems.AsNoTracking().Include(i => i.Media)
            .Where(i => i.StationId == stationId && i.DueAt > from && i.DueAt < to
                && (i.Status == PlayoutStatus.Planned || i.Status == PlayoutStatus.Synced)
                && i.Source != PlayoutSource.Fallback // Le secours cède la place.
                && (i.Source == PlayoutSource.AdBreak || i.Source == PlayoutSource.Segment
                    || i.Mode == PlayoutMode.Strict)
                && !db.Segments.Any(s => s.PlayoutItemId == i.Id))
            .ToListAsync(cancellationToken);
        return
        [
            .. segments.Select(s => new BusyTime(s.Title, s.DueAt, TimeSpan.FromMilliseconds(s.DurationMs ?? 0), s.ShowId)),
            .. items.Select(i => new BusyTime(i.Label, i.DueAt, i.Duration)),
        ];
    }

    /// <summary>Son refusé : ses interventions déjà au plan en sortent. Un élément déjà parti reste.</summary>
    private async Task WithdrawVoiceTracksAsync(Segment segment, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var items = await db.PlayoutItems.AsNoTracking()
            .Where(i => i.StationId == segment.StationId && i.WindowEnd > now
                && (i.Status == PlayoutStatus.Planned || i.Status == PlayoutStatus.Synced)
                && db.VoiceTracks.Any(v => v.Id == i.VoiceTrackId && v.AudioAssetId == segment.AudioAssetId))
            .Select(i => i.Id)
            .ToListAsync(cancellationToken);
        foreach (var id in items)
        {
            try
            {
                await plan.CancelAsync(segment.StationId, id, cancellationToken);
            }
            catch (PlayoutException exception) when (exception.Code == PlayoutErrors.AlreadyStarted)
            {
                // Déjà remis à la diffusion : rien ne coupe l'antenne.
            }
        }
    }

    private async Task WithdrawItemAsync(Segment segment, CancellationToken cancellationToken)
    {
        if (segment.PlayoutItemId is { } itemId)
        {
            await plan.CancelAsync(segment.StationId, itemId, cancellationToken);
            await alerts.LinkSegmentAsync(itemId, segment.Id, cancellationToken);
            segment.PlayoutItemId = null;
        }
    }

    private async Task<PlayoutLock> LockAsync(CancellationToken cancellationToken) =>
        await PlayoutLock.TakeAsync(
            db, (await db.FirstStationIdAsync(cancellationToken))!.Value, cancellationToken);

    private Task<ShowMemberPolicy?> PolicyAsync(Guid showId, Guid userId, CancellationToken cancellationToken) =>
        db.ShowMemberPolicies.AsNoTracking()
            .SingleOrDefaultAsync(p => p.ShowId == showId && p.UserId == userId, cancellationToken);

    private void Decide(SegmentActor actor, Segment segment)
    {
        segment.DecidedById = actor.UserId;
        segment.DecidedAt = timeProvider.GetUtcNow();
    }

    private async Task NotifyAuthorAsync(
        SegmentActor? actor, Segment segment, string type, CancellationToken cancellationToken)
    {
        if (segment.AuthorId != actor?.UserId
            && await db.Users.SingleOrDefaultAsync(
                u => u.Id == segment.AuthorId && u.IsActive, cancellationToken) is { } author)
        {
            await notifications.NotifyAsync(
                author, type, await DataAsync(segment, cancellationToken), cancellationToken);
        }
    }

    private async Task<Dictionary<string, string>> DataAsync(Segment segment, CancellationToken cancellationToken) =>
        new()
        {
            ["label"] = segment.Title,
            ["date"] = await db.LocalDateAsync(timeProvider, segment.DueAt, cancellationToken),
            ["reason"] = segment.RejectionReason ?? string.Empty,
        };

    private void Log(string action, Segment segment, object? before = null, object? after = null) =>
        audit.Add(segment.StationId, action, "segment", segment.Id, segment.Title, before, after);

    private static SegmentSnapshot Snapshot(Segment segment) => new(
        segment.ShowId, segment.AudioAssetId, segment.Title, segment.Intro, segment.DueAt, segment.WindowEnd,
        segment.Mode, segment.Status);

    private sealed record SegmentSnapshot(
        Guid ShowId, Guid SoundId, string Title, string? Intro, DateTimeOffset DueAt, DateTimeOffset WindowEnd,
        string Mode, string Status);

    private static string TitleOf(SegmentRequest request, AudioAsset sound) => Clean(request.Title) ?? sound.Title;

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
