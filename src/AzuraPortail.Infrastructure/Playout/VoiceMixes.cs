using AzuraPortail.Core.Playout;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Playout;

internal static class VoiceMixes
{
    /// <summary>
    /// Calages des enchaînements parmi ces éléments, par programmation. Ils sont figés à la programmation (ADR-65) :
    /// ceux d'avant la superposition s'appliquent aussi.
    /// </summary>
    public static async Task<IReadOnlyDictionary<Guid, VoiceMix>> VoiceMixesAsync(
        this PortalDbContext db, IEnumerable<PlayoutItem> items, CancellationToken cancellationToken)
    {
        var ids = items.Where(i => i.VoiceTrackId is not null && i.Media.Count > 1)
            .Select(i => i.VoiceTrackId!.Value).Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, VoiceMix>();
        }

        var tracks = await db.VoiceTracks.AsNoTracking()
            .Where(v => ids.Contains(v.Id) && v.VoiceLeadMs != null)
            .ToListAsync(cancellationToken);
        return tracks.ToDictionary(v => v.Id, v => v.Mix!);
    }
}
