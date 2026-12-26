using System.Collections.Immutable;
using AzuraPortail.Core;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Core.Segments;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AzuraPortail.Infrastructure.Schedules;

/// <summary>
/// L'état que la personne avait sous les yeux : le brouillon, sinon la version publiée, sinon rien. Une écriture
/// sur un autre état est refusée.
/// </summary>
public readonly record struct ScheduleToken(Guid? VersionId, int Revision);

/// <summary>Le brouillon en cours, ou la version publiée s'il n'y en a pas.</summary>
public sealed record ScheduleState(
    ScheduleToken Token, bool IsDraft, ScheduleContent Content, IReadOnlyList<ScheduleIssue> Issues);

/// <summary>Une chronique ou un rendez-vous dont l'émission autour change. Rien n'est déplacé.</summary>
/// <param name="Day">Rendez-vous de chaque semaine, ou nul pour une date précise.</param>
/// <param name="Before">Nul : un trou.</param>
public sealed record ScheduleImpact(
    Guid ShowId,
    string? Title,
    DayOfWeek? Day,
    DateOnly? Date,
    TimeOnly Time,
    ScheduleSpot? Before,
    ScheduleSpot? After);

public readonly record struct ScheduleSpot(string Kind, Guid? ShowId);

public sealed record SchedulePreview(ScheduleState State, ScheduleDiff Diff, IReadOnlyList<ScheduleImpact> Impacts);

/// <summary>Brouillon, publication et versions de la grille (GRI-01, GRI-02).</summary>
public sealed class ScheduleService(PortalDbContext db, AuditLog audit, TimeProvider time)
{
    private const string ObjectType = "schedule";

    /// <summary>Version qui fait référence, ou null avant la première publication.</summary>
    public Task<ScheduleVersion?> PublishedAsync(CancellationToken cancellationToken) =>
        Versions().Where(v => v.Status == ScheduleStatus.Published).OrderByDescending(v => v.Number)
            .AsNoTracking().FirstOrDefaultAsync(cancellationToken);

    public async Task<ScheduleState> StateAsync(CancellationToken cancellationToken)
    {
        var (current, isDraft) = await CurrentAsync(cancellationToken);
        return await ToStateAsync(current, isDraft, await ClockAsync(cancellationToken), cancellationToken);
    }

    /// <summary>Remplace tout le brouillon, ou le crée depuis la version publiée.</summary>
    public async Task<string?> SaveAsync(
        Guid userId, ScheduleToken token, ScheduleContent content, CancellationToken cancellationToken)
    {
        if (!ScheduleRules.IsValid(content) || !await ShowsExistAsync(content, cancellationToken)
            || !(await DeadClocksAsync(content, cancellationToken)).IsEmpty)
        {
            return ScheduleErrors.Invalid;
        }

        await using var transaction = await LockAsync(cancellationToken);
        var (current, isDraft) = await CurrentAsync(cancellationToken);
        if (TokenOf(current) != token)
        {
            return ScheduleErrors.Changed;
        }

        await WriteDraftAsync(userId, isDraft ? current : null, content, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    public async Task<string?> DiscardAsync(ScheduleToken token, CancellationToken cancellationToken)
    {
        await using var transaction = await LockAsync(cancellationToken);
        var (current, isDraft) = await CurrentAsync(cancellationToken);
        if (TokenOf(current) != token)
        {
            return ScheduleErrors.Changed;
        }

        if (!isDraft)
        {
            return ScheduleErrors.NoDraft;
        }

        current!.DeletedAt = time.GetUtcNow();
        audit.Add(
            current.StationId, AuditActions.ScheduleDraftDiscarded, ObjectType, current.Id, string.Empty,
            before: Summary(current.ToContent()));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>Copie une version publiée dans le brouillon. Elle repasse ensuite par la publication.</summary>
    public async Task<string?> RestoreAsync(
        Guid userId, Guid versionId, ScheduleToken token, CancellationToken cancellationToken)
    {
        await using var transaction = await LockAsync(cancellationToken);
        var version = await Versions().AsNoTracking().SingleOrDefaultAsync(
            v => v.Id == versionId && v.Status == ScheduleStatus.Published, cancellationToken);
        if (version is null)
        {
            return ScheduleErrors.NotFound;
        }

        var (current, isDraft) = await CurrentAsync(cancellationToken);
        if (TokenOf(current) != token)
        {
            return ScheduleErrors.Changed;
        }

        // Une heure type supprimée depuis laisse la place à l'AutoDJ.
        var content = version.ToContent();
        var dead = await DeadClocksAsync(content, cancellationToken);
        content = new(
            [.. content.Slots.Select(s => s.ClockId is { } id && dead.Contains(id) ? s with { ClockId = null } : s)],
            [.. content.Exceptions.Select(e =>
                e.ClockId is { } id && dead.Contains(id) ? e with { ClockId = null } : e)]);
        await WriteDraftAsync(userId, isDraft ? current : null, content, cancellationToken);
        audit.Add(
            version.StationId, AuditActions.ScheduleRestored, ObjectType, version.Id, Label(version),
            after: Summary(version.ToContent()));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    public async Task<SchedulePreview> PreviewAsync(CancellationToken cancellationToken)
    {
        var clock = await ClockAsync(cancellationToken);
        var state = await StateAsync(cancellationToken);
        var published = (await PublishedAsync(cancellationToken))?.ToContent();
        var diff = ScheduleRules.Diff(published ?? ScheduleContent.Empty, state.Content, clock.Today);

        // Avant la première publication, rien n'est prévu : rien ne peut être déplacé.
        return new(state, diff, published is null || diff.IsEmpty
            ? []
            : await ImpactsAsync(published, state.Content, diff, clock, cancellationToken));
    }

    /// <summary>Publie exactement l'état prévisualisé : le jeton le garantit.</summary>
    public async Task<string?> PublishAsync(
        Guid userId, ScheduleToken token, bool confirmGaps, CancellationToken cancellationToken)
    {
        await using var transaction = await LockAsync(cancellationToken);
        var (draft, isDraft) = await CurrentAsync(cancellationToken);
        if (TokenOf(draft) != token)
        {
            return ScheduleErrors.Changed;
        }

        if (!isDraft)
        {
            return ScheduleErrors.NoDraft;
        }

        var clock = await ClockAsync(cancellationToken);
        var issues = (await ToStateAsync(draft, isDraft, clock, cancellationToken)).Issues
            .Select(i => i.Type).ToHashSet();
        if (Refusal(issues, confirmGaps) is { } refusal)
        {
            return refusal;
        }

        var previous = await PublishedAsync(cancellationToken);
        draft!.Status = ScheduleStatus.Published;
        draft.Number = (previous?.Number ?? 0) + 1;
        draft.PublishedAt = time.GetUtcNow();
        draft.AuthorId = userId;
        audit.Add(
            draft.StationId, AuditActions.SchedulePublished, ObjectType, draft.Id, Label(draft),
            previous is null ? null : Summary(previous.ToContent()), Summary(draft.ToContent()));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    private static string? Refusal(HashSet<string> issues, bool confirmGaps) =>
        issues.Contains(ScheduleIssueType.Overlap) ? ScheduleErrors.Overlap
        : issues.Contains(ScheduleIssueType.Orphan) ? ScheduleErrors.Orphan
        : issues.Contains(ScheduleIssueType.Inactive) ? ScheduleErrors.Inactive
        : issues.Contains(ScheduleIssueType.Gap) && !confirmGaps ? ScheduleErrors.GapsNotConfirmed
        : null;

    private async Task WriteDraftAsync(
        Guid userId, ScheduleVersion? draft, ScheduleContent content, CancellationToken cancellationToken)
    {
        if (draft is null)
        {
            draft = new() { StationId = await StationIdAsync(cancellationToken), AuthorId = userId };
            db.ScheduleVersions.Add(draft);
        }
        else
        {
            // Les clés sont uniques : l'ancien contenu part avant l'arrivée du nouveau.
            draft.Slots.Clear();
            draft.Exceptions.Clear();
            await db.SaveChangesAsync(cancellationToken);
        }

        draft.AuthorId = userId;
        draft.Revision++;
        draft.Slots.AddRange(content.Slots.Select(s => new TemplateSlot
        {
            StationId = draft.StationId,
            Key = s.Key,
            Day = s.Day,
            Time = s.Time,
            DurationMinutes = s.DurationMinutes,
            Kind = s.Kind,
            ShowId = s.ShowId,
            ClockId = s.ClockId,
        }));

        // Hier compte encore : son dernier créneau peut finir aujourd'hui.
        var oldest = (await ClockAsync(cancellationToken)).Today.AddDays(-1);
        draft.Exceptions.AddRange(content.Exceptions.Where(e => e.Date >= oldest).Select(e => new ScheduleException
        {
            StationId = draft.StationId,
            Key = e.Key,
            Date = e.Date,
            Action = e.Action,
            SlotKey = e.SlotKey,
            Time = e.Time,
            DurationMinutes = e.DurationMinutes,
            Kind = e.Kind,
            ShowId = e.ShowId,
            ClockId = e.ClockId,
        }));

        // Les clés primaires sont déjà remplies : sans cela, EF croirait ces lignes existantes.
        db.AddRange(draft.Slots);
        db.AddRange(draft.Exceptions);
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<List<ScheduleImpact>> ImpactsAsync(
        ScheduleContent before,
        ScheduleContent after,
        ScheduleDiff diff,
        StationClock clock,
        CancellationToken cancellationToken)
    {
        var impacts = new List<ScheduleImpact>();
        var segments = await db.Segments.AsNoTracking()
            .Where(s => s.DueAt >= clock.UtcNow && SegmentStatus.Open.Contains(s.Status))
            .OrderBy(s => s.DueAt).ToListAsync(cancellationToken);
        foreach (var segment in segments)
        {
            AddDated(segment.ShowId, segment.Title, segment.DueAt);
        }

        var slots = await db.SegmentSlots.AsNoTracking()
            .Where(s => db.Shows.Any(show => show.Id == s.ShowId && show.IsActive))
            .OrderBy(s => s.Time).ToListAsync(cancellationToken);
        var weekly = new HashSet<(Guid, DayOfWeek)>();
        foreach (var slot in slots)
        {
            foreach (var day in slot.DayList())
            {
                var minute = ScheduleRules.WeekMinute(day, slot.Time);
                var (old, now) = (Spot(ScheduleRules.SlotAt(before, minute)), Spot(ScheduleRules.SlotAt(after, minute)));
                if (old != now)
                {
                    weekly.Add((slot.Id, day));
                    impacts.Add(new(slot.ShowId, null, day, null, slot.Time, old, now));
                }
            }
        }

        // Une exception touche sa date et, si son créneau passe minuit, la suivante.
        var dates = diff.Exceptions.Select(c => (c.After ?? c.Before)!.Date)
            .Concat(diff.Exceptions.Select(c => (c.Before ?? c.After)!.Date))
            .SelectMany(date => new[] { date, date.AddDays(1) }).Distinct().Order();
        foreach (var date in dates)
        {
            foreach (var slot in slots.Where(s =>
                s.DayList().Contains(date.DayOfWeek) && !weekly.Contains((s.Id, date.DayOfWeek))))
            {
                AddDated(slot.ShowId, null, clock.Resolve(date, slot.Time).Utc);
            }
        }

        return impacts;

        void AddDated(Guid showId, string? title, DateTimeOffset at)
        {
            var (old, now) = (
                Spot(ScheduleRules.BlockAt(before, clock, at)), Spot(ScheduleRules.BlockAt(after, clock, at)));
            if (old != now)
            {
                var local = clock.ToLocal(at).DateTime;
                impacts.Add(new(
                    showId, title, null, DateOnly.FromDateTime(local), TimeOnly.FromDateTime(local), old, now));
            }
        }
    }

    private static ScheduleSpot? Spot(SlotContent? slot) => slot is null ? null : new(slot.Kind, slot.ShowId);

    private static ScheduleSpot? Spot(PlannedBlock? block) => block is null ? null : new(block.Kind, block.ShowId);

    private async Task<ScheduleState> ToStateAsync(
        ScheduleVersion? version, bool isDraft, StationClock clock, CancellationToken cancellationToken)
    {
        var content = version?.ToContent() ?? ScheduleContent.Empty;
        return new(
            TokenOf(version), isDraft, content,
            [.. ScheduleRules.Check(content, clock), .. await InactiveAsync(content, clock.Today, cancellationToken)]);
    }

    private async Task<List<ScheduleIssue>> InactiveAsync(
        ScheduleContent content, DateOnly today, CancellationToken cancellationToken)
    {
        var active = (await db.Shows.Where(s => s.IsActive).Select(s => s.Id).ToListAsync(cancellationToken)).ToHashSet();
        return
        [
            .. content.Slots.Where(s => s.ShowId is { } id && !active.Contains(id)).Select(s => new ScheduleIssue(
                ScheduleIssueType.Inactive, s.Day, null, s.Time, s.DurationMinutes, [s.Key])),
            .. content.Exceptions.Where(e => e.Date >= today && e.ShowId is { } id && !active.Contains(id))
                .Select(e => new ScheduleIssue(
                    ScheduleIssueType.Inactive, e.Date.DayOfWeek, e.Date, e.Time!.Value, e.DurationMinutes!.Value,
                    [e.Key])),
        ];
    }

    /// <summary>Seules les émissions occupent la grille : une chronique passe dans l'une d'elles.</summary>
    private async Task<bool> ShowsExistAsync(ScheduleContent content, CancellationToken cancellationToken)
    {
        var ids = content.Slots.Select(s => s.ShowId).Concat(content.Exceptions.Select(e => e.ShowId))
            .OfType<Guid>().Distinct().ToList();
        return await db.Shows.IgnoreQueryFilters()
            .CountAsync(s => ids.Contains(s.Id) && s.Kind == ShowKind.Program, cancellationToken) == ids.Count;
    }

    /// <summary>Heures types citées qui n'existent plus.</summary>
    private async Task<ImmutableHashSet<Guid>> DeadClocksAsync(
        ScheduleContent content, CancellationToken cancellationToken)
    {
        var ids = content.Slots.Select(s => s.ClockId).Concat(content.Exceptions.Select(e => e.ClockId))
            .OfType<Guid>().ToImmutableHashSet();
        return ids.IsEmpty
            ? ids
            : ids.Except(await db.MusicClocks.Where(c => ids.Contains(c.Id)).Select(c => c.Id)
                .ToListAsync(cancellationToken));
    }

    private async Task<(ScheduleVersion? Version, bool IsDraft)> CurrentAsync(CancellationToken cancellationToken) =>
        await Versions().SingleOrDefaultAsync(v => v.Status == ScheduleStatus.Draft, cancellationToken) is { } draft
            ? (draft, true)
            : (await PublishedAsync(cancellationToken), false);

    private IQueryable<ScheduleVersion> Versions() =>
        db.ScheduleVersions.Include(v => v.Slots).Include(v => v.Exceptions).AsSplitQuery();

    /// <summary>Une seule écriture de la grille à la fois. N'empêche pas les autres tables de citer la station.</summary>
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

    private static ScheduleToken TokenOf(ScheduleVersion? version) =>
        version is null ? default : new(version.Id, version.Revision);

    private static string Label(ScheduleVersion version) => FormattableString.Invariant($"v{version.Number}");

    private static object Summary(ScheduleContent content) =>
        new { Slots = content.Slots.Count, Exceptions = content.Exceptions.Count };
}
