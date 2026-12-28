using System.Globalization;
using AzuraPortail.Core.Archive;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Devices;
using AzuraPortail.Core.Playout;
using AzuraPortail.Infrastructure.Archive;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Devices;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Api.Devices;

/// <summary>Archive de l'antenne lue par le studio (PIL-04), en lecture seule : voir docs/api/studio-v1.md.</summary>
public static class StudioArchiveEndpoints
{
    /// <summary>Le fichier en cours a pu être compté un peu avant d'être écrit sur le disque.</summary>
    private static readonly TimeSpan _unflushed = TimeSpan.FromSeconds(1);

    /// <summary>Un lecteur demande plusieurs fois la même période : une seule entrée au journal.</summary>
    private static readonly TimeSpan _sameListening = TimeSpan.FromMinutes(10);

    /// <summary>Les instants sont en UTC, à la milliseconde.</summary>
    public sealed record ArchiveRange(string Start, string End);

    /// <param name="End">Nulle : trou en cours.</param>
    public sealed record ArchiveHole(string Start, string? End, string Cause);

    /// <param name="Oldest">Nul avec <paramref name="Newest"/> : archive vide.</param>
    public sealed record ArchiveView(
        int Version,
        string? Oldest,
        string? Newest,
        IReadOnlyList<ArchiveRange> Spans,
        IReadOnlyList<ArchiveHole> Gaps);

    public static void MapStudioArchive(this IEndpointRouteBuilder studio)
    {
        studio.MapGet("/archive", ListAsync).RequireDevice(DeviceKind.AntennaLive);
        studio.MapGet("/archive/audio", AudioAsync).RequireDevice(DeviceKind.AntennaLive);
    }

    private static async Task<IResult> ListAsync(
        HttpContext context,
        PortalDbContext db,
        ArchiveStorage storage,
        TimeProvider time,
        CancellationToken cancellationToken,
        DateTimeOffset? from = null,
        DateTimeOffset? to = null)
    {
        ArchiveSpan? wanted = null;
        if (from is not null || to is not null)
        {
            if (from is not { } start || to is not { } end || Span(start, end, time) is not { } span)
            {
                return Invalid();
            }

            wanted = span;
        }

        var station = context.Features.GetRequiredFeature<DeviceFeature>().StationId;
        var files = db.ArchiveHours.AsNoTracking().Where(h => h.StationId == station);
        var first = await files.OrderBy(h => h.StartedAt).FirstOrDefaultAsync(cancellationToken);
        var last = await files.OrderByDescending(h => h.StartedAt).FirstOrDefaultAsync(cancellationToken);
        DateTimeOffset? newest = last is null ? null : ReadableEnd(last, last.Id);

        // Un premier fichier de moins d'une seconde, encore ouvert : rien n'est lisible.
        var isEmpty = first is null || newest <= first.StartedAt;

        IReadOnlyList<ArchiveSpan> spans = [];
        IReadOnlyList<ArchiveHole> gaps = [];
        if (wanted is { } period)
        {
            var before = period.Start.AddHours(-2); // Plus long qu'aucun fichier.
            var near = await files.Where(h => h.StartedAt >= before && h.StartedAt < period.End)
                .ToListAsync(cancellationToken);
            spans = ArchiveRules.Readable(
                near.Where(h => File.Exists(storage.PathOf(h.StartedAt)))
                    .Select(h => new ArchiveSpan(h.StartedAt, ReadableEnd(h, last?.Id))),
                period);

            var found = await db.ArchiveGaps.AsNoTracking()
                .Where(g => g.StationId == station && g.StartedAt < period.End
                    && (g.EndedAt == null || g.EndedAt > period.Start))
                .OrderBy(g => g.StartedAt)
                .ToListAsync(cancellationToken);
            gaps =
            [
                .. found.Select(g => new ArchiveHole(
                    Text(g.StartedAt > period.Start ? g.StartedAt : period.Start),
                    g.EndedAt is { } end ? Text(end < period.End ? end : period.End) : null,
                    g.Cause)),
            ];
        }

        context.Response.Headers.CacheControl = "private, no-store";
        return Results.Ok(new ArchiveView(
            StudioPlan.ContractVersion,
            isEmpty ? null : Text(first!.StartedAt),
            isEmpty ? null : Text(newest!.Value),
            [.. spans.Select(s => new ArchiveRange(Text(s.Start), Text(s.End)))],
            gaps));
    }

    private static async Task<IResult> AudioAsync(
        DateTimeOffset from,
        DateTimeOffset to,
        HttpContext context,
        PortalDbContext db,
        ArchiveReader reader,
        AuditLog audit,
        AuditActor actor,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (Span(from, to, time) is not { } span)
        {
            return Invalid();
        }

        var device = context.Features.GetRequiredFeature<DeviceFeature>();
        if (await reader.OpenAsync(device.StationId, span, cancellationToken) is not { } sound)
        {
            return ApiErrors.Problem(StatusCodes.Status409Conflict, ApiErrors.ArchiveGap);
        }

        // Pas de son sans trace : l'entrée est écrite avant l'envoi.
        try
        {
            var label = $"{Text(span.Start)} / {Text(span.End)}";
            var since = time.GetUtcNow() - _sameListening;
            if (!await db.AuditEntries.AnyAsync(
                e => e.ActorId == device.Id && e.Action == AuditActions.ArchiveListened
                    && e.ObjectLabel == label && e.At > since,
                cancellationToken))
            {
                actor.Set(device.Id, device.Name);
                audit.Add(
                    device.StationId, AuditActions.ArchiveListened, "device", device.Id, label,
                    after: new { Device = device.Name, From = Text(span.Start), To = Text(span.End) });
                await db.SaveChangesAsync(cancellationToken);
            }
        }
        catch
        {
            await sound.DisposeAsync();
            throw;
        }

        context.Response.Headers.CacheControl = "private, no-store";
        return Results.Stream(sound, "audio/mpeg", enableRangeProcessing: true);
    }

    /// <summary>Période demandée, à la milliseconde ; nulle si elle est refusée.</summary>
    private static ArchiveSpan? Span(DateTimeOffset from, DateTimeOffset to, TimeProvider time)
    {
        var span = new ArchiveSpan(Truncate(from), Truncate(to));

        // Rien d'aussi ancien n'est gardé, et les dates extrêmes feraient déborder les calculs.
        return span.End <= span.Start || span.End - span.Start > ArchiveRules.MaxExtract
            || (time.GetUtcNow() - span.Start).Duration() > TimeSpan.FromDays(ArchiveRules.MaxRetentionDays + 1)
                ? null
                : span;
    }

    /// <summary>Le dernier fichier, tant qu'il s'écrit, est annoncé avec une seconde de retrait.</summary>
    private static DateTimeOffset ReadableEnd(ArchiveHour file, Guid? lastId) =>
        file.Id == lastId && file.Sha256 is null ? file.EndedAt - _unflushed : file.EndedAt;

    private static DateTimeOffset Truncate(DateTimeOffset instant) =>
        new(instant.UtcTicks - (instant.UtcTicks % TimeSpan.TicksPerMillisecond), TimeSpan.Zero);

    private static string Text(DateTimeOffset instant) =>
        instant.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private static IResult Invalid() => ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest);
}
