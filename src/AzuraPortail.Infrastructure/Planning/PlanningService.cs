using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Planning;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Notifications;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Schedules;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AzuraPortail.Infrastructure.Planning;

/// <summary>La personne qui agit. <paramref name="Manages"/> : voit l'équipe, saisit pour autrui, approuve.</summary>
public readonly record struct PlanningActor(Guid UserId, bool Manages, bool IsAdmin);

public sealed record AvailabilityView(Guid Id, IReadOnlyList<DayOfWeek> Days, TimeOnly From, TimeOnly To);

public sealed record AbsenceView(Guid Id, Guid UserId, string Name, DateOnly From, DateOnly To);

/// <param name="Start">Heure de la station.</param>
public sealed record ReplacementView(
    Guid Id,
    Guid ShowId,
    string Show,
    DateOnly Date,
    Guid SlotKey,
    DateTimeOffset Start,
    DateTimeOffset End,
    Guid AbsentId,
    string Absent,
    Guid SubstituteId,
    string Substitute,
    string Status);

/// <param name="Absent">La personne a une absence ce jour-là.</param>
/// <param name="Replacement">Demande en cours sur ce créneau, ou nulle.</param>
public sealed record ShiftView(
    Guid ShowId,
    string Show,
    DateOnly Date,
    Guid SlotKey,
    string Kind,
    DateTimeOffset Start,
    DateTimeOffset End,
    bool Absent,
    ReplacementView? Replacement);

public sealed record PersonView(Guid Id, string Name);

/// <param name="Team">Absences des autres : toutes pour un responsable, sinon celles des co-animateurs.</param>
/// <param name="Requests">Demandes reçues, en cours.</param>
/// <param name="Followed">Pour un responsable : toutes les demandes en cours.</param>
/// <param name="People">Pour un responsable : pour qui il peut saisir une absence.</param>
public sealed record PlanningView(
    bool Manages,
    IReadOnlyList<AvailabilityView> Availabilities,
    IReadOnlyList<AbsenceView> Absences,
    IReadOnlyList<AbsenceView> Team,
    IReadOnlyList<ShiftView> Shifts,
    IReadOnlyList<ReplacementView> Requests,
    IReadOnlyList<ReplacementView> Followed,
    IReadOnlyList<PersonView> People);

/// <param name="Available">Une disponibilité déclarée couvre le créneau. Indicatif.</param>
public sealed record CandidateView(Guid Id, string Name, bool Available);

public sealed record ShiftRef(Guid ShowId, DateOnly Date, Guid SlotKey);

/// <summary>Disponibilités, absences et remplacements (GRI-05). Les écritures passent l'une après l'autre.</summary>
public sealed class PlanningService(
    PortalDbContext db,
    ScheduleService schedules,
    PlanningNotices notices,
    AuditLog audit,
    TimeProvider time)
{
    private const string ReplacementObject = "replacement";

    private const string AbsenceObject = "absence";

    public async Task<PlanningView> ViewAsync(PlanningActor actor, CancellationToken cancellationToken)
    {
        var clock = await ClockAsync(cancellationToken);
        var today = clock.Today;
        var me = actor.UserId;
        var people = await PeopleAsync(cancellationToken);
        var names = await db.Users.IgnoreQueryFilters().ToDictionaryAsync(u => u.Id, u => u.Name, cancellationToken);
        var shows = await db.Shows.IgnoreQueryFilters().ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
        var hosted = await HostedShowsAsync(me, cancellationToken);

        var availabilities = await db.Availabilities.AsNoTracking().Where(a => a.UserId == me)
            .OrderBy(a => a.From).ToListAsync(cancellationToken);
        var absences = await db.Absences.AsNoTracking().Where(a => a.To >= today)
            .OrderBy(a => a.From).ToListAsync(cancellationToken);
        var colleagues = actor.Manages
            ? null
            : (await db.RoleGrants.Where(g => g.Role == Role.Host && g.ShowId != null && hosted.Contains(g.ShowId.Value))
                .Select(g => g.UserId).ToListAsync(cancellationToken)).ToHashSet();

        var replacements = await db.Replacements.AsNoTracking()
            .Where(r => r.Date >= today && ReplacementStatus.Active.Contains(r.Status))
            .OrderBy(r => r.Date).ThenBy(r => r.Time).ToListAsync(cancellationToken);
        var views = replacements.Select(r => View(r, clock, shows, names)).ToList();

        var mine = PlanningRules.Shifts(
                await ContentAsync(cancellationToken), clock, today,
                today.AddDays(PlanningRules.ShiftHorizonDays))
            .Where(s => s.EndUtc > clock.UtcNow && hosted.Contains(s.ShowId))
            .Select(s => new ShiftView(
                s.ShowId, shows[s.ShowId], s.Date, s.SlotKey, s.Kind,
                clock.ToLocal(s.StartUtc), clock.ToLocal(s.EndUtc),
                absences.Any(a => a.UserId == me && a.From <= s.Date && s.Date <= a.To),
                views.FirstOrDefault(r => r.ShowId == s.ShowId && r.Date == s.Date && r.SlotKey == s.SlotKey
                    && r.AbsentId == me)));

        return new(
            actor.Manages,
            [.. availabilities.Select(a => new AvailabilityView(a.Id, [.. a.DayList()], a.From, a.To))],
            [.. absences.Where(a => a.UserId == me).Select(Absence)],
            [.. absences.Where(a => a.UserId != me && (colleagues is null || colleagues.Contains(a.UserId)))
                .Select(Absence)],
            [.. mine],
            [.. views.Where(r => r.SubstituteId == me)],
            actor.Manages ? views : [],
            actor.Manages ? [.. people.Select(p => new PersonView(p.Id, p.Name)).OrderBy(p => p.Name)] : []);

        AbsenceView Absence(Absence a) => new(a.Id, a.UserId, names[a.UserId], a.From, a.To);
    }

    public async Task<string?> AddAvailabilityAsync(
        Guid userId, IReadOnlyList<DayOfWeek> days, TimeOnly from, TimeOnly to, CancellationToken cancellationToken)
    {
        if (!PlanningRules.IsValidAvailability(days, from, to))
        {
            return PlanningErrors.Invalid;
        }

        await using var transaction = await LockAsync(cancellationToken);
        if (await db.Availabilities.CountAsync(a => a.UserId == userId, cancellationToken)
            >= PlanningRules.MaxAvailabilities)
        {
            return PlanningErrors.Invalid;
        }

        db.Availabilities.Add(new()
        {
            StationId = await StationIdAsync(cancellationToken),
            UserId = userId,
            Days = days.Aggregate(0, (mask, day) => mask | (1 << (int)day)),
            From = from,
            To = to,
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    public async Task<string?> RemoveAvailabilityAsync(Guid userId, Guid id, CancellationToken cancellationToken) =>
        await db.Availabilities.Where(a => a.Id == id && a.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken) == 0
            ? PlanningErrors.NotFound
            : null;

    public async Task<string?> AddAbsenceAsync(
        PlanningActor actor, Guid userId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        if (userId != actor.UserId && !actor.Manages)
        {
            return PlanningErrors.Forbidden;
        }

        var clock = await ClockAsync(cancellationToken);
        if (!PlanningRules.IsValidAbsence(from, to, clock.Today))
        {
            return PlanningErrors.Invalid;
        }

        await using var transaction = await LockAsync(cancellationToken);
        var person = (await PeopleAsync(cancellationToken)).SingleOrDefault(p => p.Id == userId);
        if (person is null)
        {
            return PlanningErrors.Invalid;
        }

        if (await db.Absences.AnyAsync(a => a.UserId == userId && a.From <= to && from <= a.To, cancellationToken))
        {
            return PlanningErrors.AbsenceOverlap;
        }

        var absence = new Absence
        {
            StationId = await StationIdAsync(cancellationToken),
            UserId = userId,
            From = from,
            To = to,
        };
        db.Absences.Add(absence);
        audit.Add(
            absence.StationId, AuditActions.AbsenceAdded, AbsenceObject, absence.Id, person.Name,
            after: new { from, to });
        await db.SaveChangesAsync(cancellationToken);

        var hosted = await HostedShowsAsync(userId, cancellationToken);
        var first = from > clock.Today ? from : clock.Today;
        var horizon = clock.Today.AddDays(PlanningRules.ShiftHorizonDays);
        var last = to < horizon ? to : horizon;
        if (first <= last && PlanningRules.Shifts(await ContentAsync(cancellationToken), clock, first, last)
            .Any(s => hosted.Contains(s.ShowId)))
        {
            await notices.SendAsync(
                NotificationType.PlanningAbsence,
                new Dictionary<string, string>
                {
                    ["name"] = person.Name,
                    ["from"] = PlanningNotices.Day(from),
                    ["to"] = PlanningNotices.Day(to),
                },
                await notices.ManagersAsync(cancellationToken), actor.UserId, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>Effacée pour de bon : c'est une donnée personnelle.</summary>
    public async Task<string?> RemoveAbsenceAsync(
        PlanningActor actor, Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await LockAsync(cancellationToken);
        var absence = await db.Absences.SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (absence is null || (absence.UserId != actor.UserId && !actor.Manages))
        {
            return PlanningErrors.NotFound;
        }

        var name = await db.Users.IgnoreQueryFilters().Where(u => u.Id == absence.UserId).Select(u => u.Name)
            .SingleAsync(cancellationToken);
        db.Absences.Remove(absence);
        audit.Add(
            absence.StationId, AuditActions.AbsenceRemoved, AbsenceObject, absence.Id, name,
            before: new { absence.From, absence.To });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>Collègues qui peuvent être sollicités pour ce créneau.</summary>
    public async Task<(string? Error, IReadOnlyList<CandidateView> People)> CandidatesAsync(
        PlanningActor actor, ShiftRef wanted, Guid absentId, CancellationToken cancellationToken)
    {
        var (error, shift) = await RequestableAsync(actor, wanted, absentId, cancellationToken);
        if (shift is null)
        {
            return (error, []);
        }

        var people = await EligibleAsync(shift.ShowId, absentId, cancellationToken);
        var ids = people.Select(p => p.Id).ToList();
        var windows = await db.Availabilities.AsNoTracking().Where(a => ids.Contains(a.UserId))
            .ToListAsync(cancellationToken);
        var away = await db.Absences.Where(a => ids.Contains(a.UserId) && a.From <= shift.Date && shift.Date <= a.To)
            .Select(a => a.UserId).ToListAsync(cancellationToken);

        // Absent ou sans disponibilité déclarée : rien ne les distingue, seules les dates des co-animateurs se voient.
        return (null, [.. people
            .Select(p => new CandidateView(p.Id, p.Name, !away.Contains(p.Id) && windows.Any(w =>
                w.UserId == p.Id && PlanningRules.Covers(w, shift.Date, shift.Time, shift.DurationMinutes))))
            .OrderByDescending(c => c.Available).ThenBy(c => c.Name)]);
    }

    public async Task<string?> ProposeAsync(
        PlanningActor actor,
        ShiftRef wanted,
        Guid absentId,
        Guid substituteId,
        CancellationToken cancellationToken)
    {
        await using var transaction = await LockAsync(cancellationToken);
        var (error, shift) = await RequestableAsync(actor, wanted, absentId, cancellationToken);
        if (shift is null)
        {
            return error;
        }

        if ((await EligibleAsync(shift.ShowId, absentId, cancellationToken)).All(p => p.Id != substituteId))
        {
            return PlanningErrors.Substitute;
        }

        if (await db.Replacements.AnyAsync(
            r => r.ShowId == shift.ShowId && r.Date == shift.Date && r.SlotKey == shift.SlotKey
                && r.AbsentId == absentId && ReplacementStatus.Active.Contains(r.Status),
            cancellationToken))
        {
            return PlanningErrors.Exists;
        }

        var replacement = new Replacement
        {
            StationId = await StationIdAsync(cancellationToken),
            ShowId = shift.ShowId,
            Date = shift.Date,
            SlotKey = shift.SlotKey,
            Time = shift.Time,
            DurationMinutes = shift.DurationMinutes,
            AbsentId = absentId,
            SubstituteId = substituteId,
            Status = ReplacementStatus.Proposed,
        };
        db.Replacements.Add(replacement);
        await LogAsync(replacement, AuditActions.ReplacementProposed, cancellationToken);
        await NotifyAsync(
            replacement, NotificationType.PlanningProposed, [substituteId], actor.UserId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>Réponse du collègue sollicité.</summary>
    public async Task<string?> AnswerAsync(
        PlanningActor actor, Guid id, bool accept, CancellationToken cancellationToken)
    {
        await using var transaction = await LockAsync(cancellationToken);
        var replacement = await db.Replacements.SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (replacement is null || replacement.SubstituteId != actor.UserId)
        {
            return PlanningErrors.NotFound;
        }

        if (replacement.Status != ReplacementStatus.Proposed
            || await HasStartedAsync(replacement, cancellationToken))
        {
            return PlanningErrors.State;
        }

        replacement.Status = accept ? ReplacementStatus.Accepted : ReplacementStatus.Declined;
        replacement.AnsweredAt = time.GetUtcNow();
        await LogAsync(
            replacement, accept ? AuditActions.ReplacementAccepted : AuditActions.ReplacementDeclined,
            cancellationToken);
        await NotifyAsync(
            replacement,
            accept ? NotificationType.PlanningAccepted : NotificationType.PlanningDeclined,
            accept
                ? [replacement.AbsentId, .. await notices.ManagersAsync(cancellationToken)]
                : [replacement.AbsentId],
            actor.UserId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>Décision du responsable, qui ne tranche pas un remplacement qui le concerne.</summary>
    public async Task<string?> DecideAsync(
        PlanningActor actor, Guid id, bool approve, CancellationToken cancellationToken)
    {
        if (!actor.Manages)
        {
            return PlanningErrors.Forbidden;
        }

        await using var transaction = await LockAsync(cancellationToken);
        var replacement = await db.Replacements.SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (replacement is null)
        {
            return PlanningErrors.NotFound;
        }

        if (!actor.IsAdmin && (replacement.AbsentId == actor.UserId || replacement.SubstituteId == actor.UserId))
        {
            return PlanningErrors.SelfApproval;
        }

        if (replacement.Status != ReplacementStatus.Accepted
            || await HasStartedAsync(replacement, cancellationToken))
        {
            return PlanningErrors.State;
        }

        replacement.Status = approve ? ReplacementStatus.Approved : ReplacementStatus.Rejected;
        replacement.DecidedById = actor.UserId;
        replacement.DecidedAt = time.GetUtcNow();
        await LogAsync(
            replacement, approve ? AuditActions.ReplacementApproved : AuditActions.ReplacementRejected,
            cancellationToken);
        await NotifyAsync(
            replacement, approve ? NotificationType.PlanningApproved : NotificationType.PlanningRejected,
            [replacement.AbsentId, replacement.SubstituteId], actor.UserId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    public async Task<string?> CancelAsync(PlanningActor actor, Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await LockAsync(cancellationToken);
        var replacement = await db.Replacements.SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (replacement is null || (replacement.AbsentId != actor.UserId && !actor.Manages))
        {
            return PlanningErrors.NotFound;
        }

        if (!ReplacementStatus.Active.Contains(replacement.Status)
            || await HasStartedAsync(replacement, cancellationToken))
        {
            return PlanningErrors.State;
        }

        replacement.Status = ReplacementStatus.Cancelled;
        await LogAsync(replacement, AuditActions.ReplacementCancelled, cancellationToken);
        await NotifyAsync(
            replacement, NotificationType.PlanningCancelled,
            [replacement.AbsentId, replacement.SubstituteId], actor.UserId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>
    /// Met les demandes en accord avec la grille publiée et les comptes : caducité, nouvel horaire à réaccepter,
    /// expiration, rappel. Appelé après une publication et par le travail périodique.
    /// </summary>
    public async Task ReconcileAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await LockAsync(cancellationToken);
        var clock = await ClockAsync(cancellationToken);
        var now = clock.UtcNow;
        var today = clock.Today;
        var open = await db.Replacements
            .Where(r => r.Date >= today.AddDays(-1) && ReplacementStatus.Active.Contains(r.Status))
            .ToListAsync(cancellationToken);
        if (open.Count == 0)
        {
            return;
        }

        var shifts = PlanningRules.Shifts(
            await ContentAsync(cancellationToken), clock, open.Min(r => r.Date), open.Max(r => r.Date));
        var people = (await PeopleAsync(cancellationToken)).Select(p => p.Id).ToHashSet();
        var hosts = (await db.RoleGrants.Where(g => g.Role == Role.Host && g.ShowId != null)
                .Select(g => new { g.UserId, ShowId = g.ShowId!.Value }).ToListAsync(cancellationToken))
            .Select(g => (g.UserId, g.ShowId)).ToHashSet();
        foreach (var replacement in open)
        {
            // Un créneau commencé ne change plus.
            if (StartOf(replacement, clock) <= now)
            {
                if (replacement.Status != ReplacementStatus.Approved)
                {
                    replacement.Status = ReplacementStatus.Expired;
                    await NotifyAsync(
                        replacement, NotificationType.PlanningExpired,
                        [replacement.AbsentId, .. await notices.ManagersAsync(cancellationToken)],
                        null, cancellationToken);
                }

                continue;
            }

            var shift = shifts.FirstOrDefault(s => s.ShowId == replacement.ShowId && s.Date == replacement.Date
                && s.SlotKey == replacement.SlotKey);
            if (shift is null || !hosts.Contains((replacement.AbsentId, replacement.ShowId))
                || !people.Contains(replacement.AbsentId) || !people.Contains(replacement.SubstituteId))
            {
                var wasApproved = replacement.Status == ReplacementStatus.Approved;
                replacement.Status = ReplacementStatus.Lapsed;
                await NotifyAsync(
                    replacement, NotificationType.PlanningLapsed,
                    [replacement.AbsentId, replacement.SubstituteId,
                        .. wasApproved ? await notices.ManagersAsync(cancellationToken) : []],
                    null, cancellationToken);
            }
            else if (shift.Time != replacement.Time || shift.DurationMinutes != replacement.DurationMinutes)
            {
                replacement.Time = shift.Time;
                replacement.DurationMinutes = shift.DurationMinutes;
                replacement.Status = ReplacementStatus.Proposed;
                replacement.AnsweredAt = null;
                replacement.DecidedAt = null;
                replacement.DecidedById = null;
                replacement.RemindedAt = null;
                await NotifyAsync(
                    replacement, NotificationType.PlanningChanged,
                    [replacement.AbsentId, replacement.SubstituteId], null, cancellationToken);
            }
            else if (replacement.Status != ReplacementStatus.Approved && replacement.RemindedAt is null
                && PlanningRules.IsReminderDue(replacement.CreatedAt, shift.StartUtc, now))
            {
                replacement.RemindedAt = now;
                await NotifyAsync(
                    replacement, NotificationType.PlanningReminder,
                    [replacement.AbsentId, .. await notices.ManagersAsync(cancellationToken)],
                    null, cancellationToken);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Demandes que ce contenu de grille rendrait caduques ou ferait réaccepter.</summary>
    public async Task<IReadOnlyList<ReplacementView>> AffectedAsync(
        ScheduleContent content, CancellationToken cancellationToken)
    {
        var clock = await ClockAsync(cancellationToken);
        var open = (await db.Replacements.AsNoTracking()
                .Where(r => r.Date >= clock.Today && ReplacementStatus.Active.Contains(r.Status))
                .OrderBy(r => r.Date).ThenBy(r => r.Time).ToListAsync(cancellationToken))
            .Where(r => StartOf(r, clock) > clock.UtcNow).ToList();
        if (open.Count == 0)
        {
            return [];
        }

        var shifts = PlanningRules.Shifts(content, clock, open.Min(r => r.Date), open.Max(r => r.Date));
        var names = await db.Users.IgnoreQueryFilters().ToDictionaryAsync(u => u.Id, u => u.Name, cancellationToken);
        var shows = await db.Shows.IgnoreQueryFilters().ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
        return [.. open
            .Where(r => !shifts.Any(s => s.ShowId == r.ShowId && s.Date == r.Date && s.SlotKey == r.SlotKey
                && s.Time == r.Time && s.DurationMinutes == r.DurationMinutes))
            .Select(r => View(r, clock, shows, names))];
    }

    /// <summary>Créneaux qu'un remplacement approuvé confie à cette personne : leurs conducteurs lui sont ouverts.</summary>
    public async Task<IReadOnlySet<ShiftRef>> SubstitutionsAsync(Guid userId, CancellationToken cancellationToken)
    {
        // Le rôle a pu être retiré depuis, avant le passage du travail périodique.
        if (!await db.RoleGrants.AnyAsync(
            g => g.UserId == userId && (g.Role == Role.Host || g.Role == Role.StationManager || g.Role == Role.Admin),
            cancellationToken))
        {
            return new HashSet<ShiftRef>();
        }

        return (await db.Replacements
                .Where(r => r.SubstituteId == userId && r.Status == ReplacementStatus.Approved)
                .Select(r => new ShiftRef(r.ShowId, r.Date, r.SlotKey))
                .ToListAsync(cancellationToken))
            .ToHashSet();
    }

    /// <summary>Le créneau visé, si la demande peut être faite pour cette personne.</summary>
    private async Task<(string? Error, Shift? Shift)> RequestableAsync(
        PlanningActor actor, ShiftRef wanted, Guid absentId, CancellationToken cancellationToken)
    {
        if (absentId != actor.UserId && !actor.Manages)
        {
            return (PlanningErrors.Forbidden, null);
        }

        var clock = await ClockAsync(cancellationToken);
        if (wanted.Date < clock.Today || wanted.Date > clock.Today.AddDays(PlanningRules.ShiftHorizonDays)
            || !(await HostedShowsAsync(absentId, cancellationToken)).Contains(wanted.ShowId))
        {
            return (PlanningErrors.Shift, null);
        }

        var shift = PlanningRules
            .Shifts(await ContentAsync(cancellationToken), clock, wanted.Date, wanted.Date)
            .FirstOrDefault(s => s.ShowId == wanted.ShowId && s.SlotKey == wanted.SlotKey
                && s.StartUtc > clock.UtcNow);
        return shift is null ? (PlanningErrors.Shift, null) : (null, shift);
    }

    /// <summary>Comptes en service qui tiennent un planning : animateurs, responsables, admins.</summary>
    private async Task<List<PersonView>> PeopleAsync(CancellationToken cancellationToken) =>
        await db.Users
            .Where(u => u.IsActive && u.PasswordHash != null && u.Grants.Any(g =>
                g.Role == Role.Host || g.Role == Role.StationManager || g.Role == Role.Admin))
            .Select(u => new PersonView(u.Id, u.Name))
            .ToListAsync(cancellationToken);

    /// <summary>Un co-animateur est déjà sur le créneau : il ne remplace pas.</summary>
    private async Task<List<PersonView>> EligibleAsync(
        Guid showId, Guid absentId, CancellationToken cancellationToken)
    {
        var onShow = await db.RoleGrants.Where(g => g.Role == Role.Host && g.ShowId == showId)
            .Select(g => g.UserId).ToListAsync(cancellationToken);
        return [.. (await PeopleAsync(cancellationToken)).Where(p => p.Id != absentId && !onShow.Contains(p.Id))];
    }

    /// <summary>Émissions dont la personne est animatrice attitrée. Un rôle sur toute la station ne compte pas.</summary>
    private async Task<List<Guid>> HostedShowsAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.RoleGrants.Where(g => g.UserId == userId && g.Role == Role.Host && g.ShowId != null)
            .Select(g => g.ShowId!.Value).ToListAsync(cancellationToken);

    private async Task<bool> HasStartedAsync(Replacement replacement, CancellationToken cancellationToken)
    {
        var clock = await ClockAsync(cancellationToken);
        return StartOf(replacement, clock) <= clock.UtcNow;
    }

    private static DateTimeOffset StartOf(Replacement replacement, StationClock clock) =>
        clock.Resolve(replacement.Date, replacement.Time).Utc;

    private static ReplacementView View(
        Replacement r, StationClock clock, Dictionary<Guid, string> shows, Dictionary<Guid, string> names)
    {
        var end = r.Date.ToDateTime(r.Time).AddMinutes(r.DurationMinutes);
        return new(
            r.Id, r.ShowId, shows[r.ShowId], r.Date, r.SlotKey,
            clock.ToLocal(StartOf(r, clock)),
            clock.ToLocal(clock.Resolve(DateOnly.FromDateTime(end), TimeOnly.FromDateTime(end)).Utc),
            r.AbsentId, names[r.AbsentId], r.SubstituteId, names[r.SubstituteId], r.Status);
    }

    private async Task LogAsync(Replacement replacement, string action, CancellationToken cancellationToken)
    {
        var show = await db.Shows.IgnoreQueryFilters().Where(s => s.Id == replacement.ShowId).Select(s => s.Name)
            .SingleAsync(cancellationToken);
        audit.Add(
            replacement.StationId, action, ReplacementObject, replacement.Id,
            $"{show}, {PlanningNotices.Day(replacement.Date)}",
            after: new { replacement.Status, replacement.AbsentId, replacement.SubstituteId });
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task NotifyAsync(
        Replacement replacement,
        string type,
        IEnumerable<Guid> recipients,
        Guid? except,
        CancellationToken cancellationToken)
    {
        var names = await db.Users.IgnoreQueryFilters()
            .Where(u => u.Id == replacement.AbsentId || u.Id == replacement.SubstituteId)
            .ToDictionaryAsync(u => u.Id, u => u.Name, cancellationToken);
        var show = await db.Shows.IgnoreQueryFilters().Where(s => s.Id == replacement.ShowId).Select(s => s.Name)
            .SingleAsync(cancellationToken);
        await notices.SendAsync(
            type,
            new Dictionary<string, string>
            {
                ["name"] = names[replacement.AbsentId],
                ["substitute"] = names[replacement.SubstituteId],
                ["show"] = show,
                ["date"] = PlanningNotices.Day(replacement.Date),
                ["time"] = PlanningNotices.Hour(replacement.Time),
            },
            recipients, except, cancellationToken);
    }

    private async Task<ScheduleContent> ContentAsync(CancellationToken cancellationToken) =>
        (await schedules.PublishedAsync(cancellationToken))?.ToContent() ?? ScheduleContent.Empty;

    private async Task<IDbContextTransaction> LockAsync(CancellationToken cancellationToken)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM station FOR NO KEY UPDATE", cancellationToken);
        return transaction;
    }

    private Task<Guid> StationIdAsync(CancellationToken cancellationToken) =>
        db.Stations.Select(s => s.Id).SingleAsync(cancellationToken);

    private async Task<StationClock> ClockAsync(CancellationToken cancellationToken) => StationClock.TryCreate(
        await db.Stations.Select(s => s.TimeZone).SingleAsync(cancellationToken), time)!;
}
