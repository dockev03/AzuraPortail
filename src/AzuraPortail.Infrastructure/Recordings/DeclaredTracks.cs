using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Plays;
using AzuraPortail.Core.Recordings;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Recordings;

/// <summary>
/// Titres déclarés d'une émission enregistrée (PAD-05, QO-15) : posés à l'heure prouvée de leur partie, et seulement
/// s'ils ont commencé dans ce qui est passé. Récrits à chaque jugement : une preuve tardive les corrige.
/// </summary>
internal static class DeclaredTracks
{
    public static async Task WriteAsync(
        PortalDbContext db, PlayoutItem item, List<Play> journal, HashSet<Guid> strict,
        CancellationToken cancellationToken)
    {
        var pieces = PlayoutProof.Pieces(item, journal, strict);
        var wanted = new List<DeclaredTrack>();
        if (pieces.Count > 0)
        {
            var partIds = item.Media.Select(m => m.RecordingPartId).OfType<Guid>().ToList();
            var tracks = (await db.RecordingTracks.AsNoTracking().Where(t => partIds.Contains(t.PartId))
                .ToListAsync(cancellationToken)).ToLookup(t => t.PartId);
            foreach (var media in item.Media.Where(m => m.RecordingPartId is not null && pieces.ContainsKey(m.Position)))
            {
                var aired = pieces[media.Position].Select(p => (p.StartedAt, p.EndedAt)).ToList();
                var trimmed = await TrimmedAsync(db, media.AudioVersionId!.Value, cancellationToken);
                foreach (var track in tracks[media.RecordingPartId!.Value])
                {
                    var offset = TimeSpan.FromMilliseconds(Math.Max(0, track.OffsetMs - trimmed));
                    if (DeclaredTrack.At(aired, offset) is { } at)
                    {
                        wanted.Add(new()
                        {
                            StationId = item.StationId,
                            PlayoutItemId = item.Id,
                            RecordingTrackId = track.Id,
                            StartedAt = at,
                            PartEndedAt = aired[^1].EndedAt,
                            Title = track.Title,
                            Artist = track.Artist,
                            DurationMs = track.DurationMs,
                            Isrc = track.Isrc,
                        });
                    }
                }
            }
        }

        var existing = await db.DeclaredTracks.Where(t => t.PlayoutItemId == item.Id).ToListAsync(cancellationToken);
        if (existing.Select(Key).ToHashSet().SetEquals(wanted.Select(Key)))
        {
            return;
        }

        await db.DeclaredTracks.Where(t => t.PlayoutItemId == item.Id).ExecuteDeleteAsync(cancellationToken);
        existing.ForEach(track => db.Entry(track).State = EntityState.Detached);
        db.DeclaredTracks.AddRange(wanted);

        static (Guid, DateTimeOffset, DateTimeOffset) Key(DeclaredTrack t) =>
            (t.RecordingTrackId, t.StartedAt, t.PartEndedAt);
    }

    /// <summary>Silence retiré au début de la version diffusée : les positions sont gardées sur l'original.</summary>
    private static async Task<int> TrimmedAsync(
        PortalDbContext db, Guid versionId, CancellationToken cancellationToken)
    {
        var version = await db.AudioVersions.AsNoTracking().SingleAsync(v => v.Id == versionId, cancellationToken);
        var silence = await db.AudioVersions.Where(v => v.AssetId == version.AssetId).OrderBy(v => v.Number)
            .Select(v => v.LeadingSilenceMs).FirstAsync(cancellationToken);
        return RecordingRules.TrimmedStartMs(version.Origin, silence);
    }
}
