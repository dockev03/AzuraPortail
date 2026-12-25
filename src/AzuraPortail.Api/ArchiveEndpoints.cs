using System.Globalization;
using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Archive;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Playout;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Archive;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Api;

/// <summary>Archive de l'antenne (PIL-04) : une journée, et le son entre deux instants.</summary>
public static class ArchiveEndpoints
{
    /// <summary>Tous les instants sont à l'heure de la station, décalage compris.</summary>
    public sealed record SpanView(DateTimeOffset Start, DateTimeOffset End);

    /// <param name="End">Nulle : trou en cours.</param>
    public sealed record GapView(DateTimeOffset Start, DateTimeOffset? End, string Cause);

    public sealed record BlockView(DateTimeOffset Start, DateTimeOffset End, string? Show, string Kind);

    /// <summary>Passage prouvé. <paramref name="Kind"/> nul : un titre hors du plan.</summary>
    public sealed record PlayView(DateTimeOffset Start, DateTimeOffset End, string? Title, string? Artist, string? Kind);

    public sealed record MarkerView(DateTimeOffset At, string? Label);

    /// <param name="Hours">Début de chaque heure réelle : 23 ou 25 les jours de changement d'heure.</param>
    /// <param name="Windows">Périodes que la personne peut écouter.</param>
    public sealed record DayView(
        DateOnly Date,
        DateOnly Today,
        DateTimeOffset End,
        int RetentionDays,
        IReadOnlyList<DateTimeOffset> Hours,
        IReadOnlyList<SpanView> Files,
        IReadOnlyList<GapView> Gaps,
        IReadOnlyList<SpanView> Windows,
        IReadOnlyList<BlockView> Blocks,
        IReadOnlyList<PlayView> Plays,
        IReadOnlyList<MarkerView> Markers);

    public static void MapArchive(this IEndpointRouteBuilder routes)
    {
        var archive = routes.MapGroup("/api/archive");
        archive.MapGet("/days/{date}", DayAsync).RequireActiveAccount();
        archive.MapGet("/audio", AudioAsync).RequireActiveAccount();
    }

    private static async Task<IResult> DayAsync(
        DateOnly date,
        HttpContext context,
        PortalDbContext db,
        ArchiveAccess access,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var user = context.Features.GetRequiredFeature<SignedInUser>();
        if (!await access.HasAnyAsync(user.Rights, cancellationToken))
        {
            return Refused();
        }

        var clock = await SegmentEndpoints.ClockAsync(db, time, cancellationToken);
        if (Math.Abs(date.DayNumber - clock.Today.DayNumber) > ArchiveRules.MaxRetentionDays + 1)
        {
            return Invalid(); // Rien d'aussi ancien n'est gardé, et les dates extrêmes ne se convertissent pas.
        }

        var retention = await db.Stations.Select(s => s.ArchiveRetentionDays).FirstOrDefaultAsync(cancellationToken);
        var bounds = clock.DayOf(date);
        var (start, end) = (bounds.StartUtc, bounds.EndUtc);
        var day = new ArchiveSpan(start, end);
        SpanView View(ArchiveSpan span) => new(clock.ToLocal(span.Start), clock.ToLocal(span.End));
        ArchiveSpan Clip(DateTimeOffset from, DateTimeOffset to) =>
            new(from > start ? from : start, to < end ? to : end);

        var windows = await access.WindowsAsync(user.Rights, user.UserId, clock, day, cancellationToken);
        bool Hears(DateTimeOffset from, DateTimeOffset to) => windows.Any(w => w.Start < to && w.End > from);

        var before = start.AddHours(-2);
        var files = await db.ArchiveHours.AsNoTracking()
            .Where(h => h.StartedAt >= before && h.StartedAt < end)
            .OrderBy(h => h.StartedAt)
            .ToListAsync(cancellationToken);
        var gaps = await db.ArchiveGaps.AsNoTracking()
            .Where(g => g.StartedAt < end && (g.EndedAt == null || g.EndedAt > start))
            .OrderBy(g => g.StartedAt)
            .ToListAsync(cancellationToken);
        var names = await db.Shows.IgnoreQueryFilters().AsNoTracking()
            .ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
        var blocks = await access.BlocksAsync(clock, day, cancellationToken);
        var plays = await PlaysAsync(db, day, cancellationToken);
        var markers = await db.AirEvents.AsNoTracking()
            .Where(e => e.Type == AirEventType.Marker && e.At >= start && e.At < end)
            .OrderBy(e => e.At)
            .ToListAsync(cancellationToken);

        return Results.Ok(new DayView(
            date,
            clock.Today,
            clock.ToLocal(end),
            retention,
            [.. Enumerable.Range(0, (int)Math.Ceiling((end - start).TotalHours))
                .Select(i => clock.ToLocal(start.AddHours(i)))],
            [.. files.Where(f => f.EndedAt > start).Select(f => View(Clip(f.StartedAt, f.EndedAt)))],
            [.. gaps.Select(g => new GapView(
                clock.ToLocal(g.StartedAt > start ? g.StartedAt : start),
                g.EndedAt is { } gapEnd ? clock.ToLocal(gapEnd < end ? gapEnd : end) : null,
                g.Cause))],
            [.. windows.Select(View)],
            [.. blocks.Select(b => new BlockView(
                clock.ToLocal(b.Span.Start), clock.ToLocal(b.Span.End),
                b.ShowId is { } show ? names.GetValueOrDefault(show) : null, b.Kind))],
            [.. plays.Where(p => Hears(p.Start, p.End))
                .Select(p => p with { Start = clock.ToLocal(p.Start), End = clock.ToLocal(p.End) })],
            [.. markers.Where(m => Hears(m.At, m.At.AddTicks(1)))
                .Select(m => new MarkerView(clock.ToLocal(m.At), m.Label))]));
    }

    /// <summary>Passages utiles comme repères : ceux du plan, et les titres nommés par le studio.</summary>
    private static async Task<List<PlayView>> PlaysAsync(
        PortalDbContext db, ArchiveSpan day, CancellationToken cancellationToken)
    {
        var plays = await db.Plays.AsNoTracking()
            .Where(p => p.StartedAt < day.End && p.EndedAt > day.Start && (p.PlanItemId != null || p.Title != null))
            .OrderBy(p => p.StartedAt)
            .Select(p => new { p.StartedAt, p.EndedAt, p.Title, p.Artist, p.PlanItemId })
            .ToListAsync(cancellationToken);
        var ids = plays.Select(p => p.PlanItemId).OfType<Guid>().Distinct().ToList();
        var kinds = await db.PlayoutItems.IgnoreQueryFilters().AsNoTracking().Where(i => ids.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id, i => i.Source, cancellationToken);
        var titles = (await db.Segments.AsNoTracking()
                .Where(s => s.PlayoutItemId != null && ids.Contains(s.PlayoutItemId.Value))
                .Select(s => new { Item = s.PlayoutItemId!.Value, s.Title })
                .ToListAsync(cancellationToken))
            .GroupBy(s => s.Item).ToDictionary(g => g.Key, g => g.First().Title);
        return
        [
            .. plays.Select(p => new PlayView(
                p.StartedAt, p.EndedAt,
                p.Title ?? (p.PlanItemId is { } item ? titles.GetValueOrDefault(item) : null),
                p.Artist,
                p.PlanItemId is { } id ? kinds.GetValueOrDefault(id) : null)),
        ];
    }

    /// <summary>Écoute, ou extrait avec <paramref name="download"/>. Refusé si la période touche un trou.</summary>
    private static async Task<IResult> AudioAsync(
        DateTimeOffset from,
        DateTimeOffset to,
        bool? download,
        HttpContext context,
        PortalDbContext db,
        ArchiveAccess access,
        ArchiveReader reader,
        AuditLog audit,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var span = new ArchiveSpan(from.ToUniversalTime(), to.ToUniversalTime());
        var clock = await SegmentEndpoints.ClockAsync(db, time, cancellationToken);
        if (span.End <= span.Start || span.End - span.Start > ArchiveRules.MaxExtract
            || (clock.UtcNow - span.Start).Duration() > TimeSpan.FromDays(ArchiveRules.MaxRetentionDays + 1))
        {
            return Invalid();
        }

        // Une période à cheval sur une partie interdite est refusée en entier.
        var user = context.Features.GetRequiredFeature<SignedInUser>();
        var windows = await access.WindowsAsync(user.Rights, user.UserId, clock, span, cancellationToken);
        if (!windows.Contains(span))
        {
            return Refused();
        }

        if (await reader.OpenAsync(span, cancellationToken) is not { } sound)
        {
            return ApiErrors.Problem(StatusCodes.Status409Conflict, ApiErrors.ArchiveGap);
        }

        string? name = null;
        if (download == true)
        {
            var local = clock.ToLocal(span.Start);
            name = local.ToString("'archive-'yyyy-MM-dd'_'HH'h'mm'm'ss", CultureInfo.InvariantCulture)
                + local.ToString("zzz", CultureInfo.InvariantCulture).Replace(":", "", StringComparison.Ordinal)
                + ".mp3";
            audit.Add(
                await db.Stations.Select(s => s.Id).FirstAsync(cancellationToken),
                AuditActions.ArchiveExtracted, "archive", null, name,
                after: new { From = local, To = clock.ToLocal(span.End) });
            await db.SaveChangesAsync(cancellationToken);
        }

        context.Response.Headers.CacheControl = "private, no-store";
        context.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.Stream(sound, "audio/mpeg", name, enableRangeProcessing: true);
    }

    private static IResult Refused() => ApiErrors.Problem(StatusCodes.Status403Forbidden, ApiErrors.Forbidden);

    private static IResult Invalid() => ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest);
}
