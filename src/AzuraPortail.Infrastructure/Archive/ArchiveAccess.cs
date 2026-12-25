using AzuraPortail.Core.Access;
using AzuraPortail.Core.Archive;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Archive;

/// <summary>Bloc de la grille qui était publiée à ce moment-là, et non de celle d'aujourd'hui.</summary>
public sealed record PastBlock(Guid? ShowId, string Kind, ArchiveSpan Span);

/// <summary>Ce qu'une personne peut écouter de l'archive (SECURITY.md).</summary>
public sealed class ArchiveAccess(PortalDbContext db)
{
    /// <summary>Tout, sans regarder la grille ni les passages.</summary>
    public static bool HearsAll(EffectiveRights rights) => rights.Allows(PortalAction.ListenArchive, AccessLevel.Read);

    /// <summary>Extraits d'une campagne : tout pour qui entend tout, sinon le commercial qui l'a créée.</summary>
    public static bool HearsCampaign(EffectiveRights rights, Guid userId, Guid createdById) =>
        HearsAll(rights)
        || (userId == createdById && rights.Allows(
            PortalAction.ListenArchive, AccessLevel.Read, verified: AccessCondition.CampaignExtract));

    /// <summary>Faux : aucun rôle n'ouvre l'archive, même en partie.</summary>
    public async Task<bool> HasAnyAsync(EffectiveRights rights, CancellationToken cancellationToken) =>
        HearsAll(rights)
        || (await db.Shows.Select(s => s.Id).ToListAsync(cancellationToken))
            .Any(show => HearsShow(rights, show) || HearsOwn(rights, show));

    /// <summary>Périodes ouvertes à la personne, coupées aux bornes demandées.</summary>
    public async Task<IReadOnlyList<ArchiveSpan>> WindowsAsync(
        EffectiveRights rights,
        Guid userId,
        StationClock clock,
        ArchiveSpan wanted,
        CancellationToken cancellationToken)
    {
        if (HearsAll(rights))
        {
            return [wanted];
        }

        var near = new ArchiveSpan(wanted.Start - ArchiveRules.Margin, wanted.End + ArchiveRules.Margin);
        var shows = (await BlocksAsync(clock, near, cancellationToken))
            .Where(b => b.ShowId is { } show && HearsShow(rights, show))
            .Select(b => b.Span);

        // Passages prouvés dans le journal, jamais supposés d'après l'heure prévue.
        var aired = await db.Segments.AsNoTracking()
            .Where(s => s.PlayoutItemId != null)
            .Join(
                db.Plays.Where(p => p.StartedAt < near.End && p.EndedAt > near.Start),
                s => s.PlayoutItemId,
                p => p.PlanItemId,
                (s, p) => new { s.ShowId, s.AuthorId, p.StartedAt, p.EndedAt })
            .ToListAsync(cancellationToken);
        var plays = aired
            .Where(p => HearsShow(rights, p.ShowId) || (p.AuthorId == userId && HearsOwn(rights, p.ShowId)))
            .Select(p => new ArchiveSpan(p.StartedAt, p.EndedAt));

        return ArchiveRules.Merge(shows.Concat(plays)
            .Select(s => new ArchiveSpan(s.Start - ArchiveRules.Margin, s.End + ArchiveRules.Margin))
            .Select(s => new ArchiveSpan(
                s.Start > wanted.Start ? s.Start : wanted.Start, s.End < wanted.End ? s.End : wanted.End)));
    }

    /// <summary>Blocs passés, chacun lu dans la version de la grille en vigueur à son heure.</summary>
    public async Task<IReadOnlyList<PastBlock>> BlocksAsync(
        StationClock clock, ArchiveSpan wanted, CancellationToken cancellationToken)
    {
        var published = await db.ScheduleVersions.AsNoTracking()
            .Where(v => v.Status == ScheduleStatus.Published && v.PublishedAt < wanted.End)
            .OrderBy(v => v.PublishedAt)
            .Select(v => new { v.Id, v.PublishedAt })
            .ToListAsync(cancellationToken);
        var blocks = new List<PastBlock>();
        for (var i = 0; i < published.Count; i++)
        {
            var start = published[i].PublishedAt!.Value;
            var end = i + 1 < published.Count ? published[i + 1].PublishedAt!.Value : wanted.End;
            var from = start > wanted.Start ? start : wanted.Start;
            var to = end < wanted.End ? end : wanted.End;
            if (to <= from)
            {
                continue;
            }

            var id = published[i].Id;
            var version = await db.ScheduleVersions.AsNoTracking()
                .Include(v => v.Slots).Include(v => v.Exceptions).AsSplitQuery()
                .SingleAsync(v => v.Id == id, cancellationToken);

            // La veille compte : un bloc peut passer minuit.
            blocks.AddRange(ScheduleRules
                .Airings(version.ToContent(), clock, clock.DateOf(from).AddDays(-1), clock.DateOf(to))
                .Select(b => new PastBlock(b.Planned.ShowId, b.Planned.Kind, new(
                    b.StartUtc > from ? b.StartUtc : from, b.EndUtc < to ? b.EndUtc : to)))
                .Where(b => b.Span.End > b.Span.Start));
        }

        return blocks;
    }

    private static bool HearsShow(EffectiveRights rights, Guid show) =>
        rights.Allows(PortalAction.ListenArchive, AccessLevel.Read, show);

    private static bool HearsOwn(EffectiveRights rights, Guid show) =>
        rights.Allows(PortalAction.ListenArchive, AccessLevel.Read, show, AccessCondition.OwnAiring);
}
