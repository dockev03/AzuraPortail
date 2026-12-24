using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Audio;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Ads;

/// <summary>Écran type actif. <paramref name="SpotRoomMs"/> : place pour les spots, nulle si un jingle n'est pas prêt.</summary>
internal sealed record TemplateRoom(AdBreakTemplate Template, long? SpotRoomMs);

/// <summary>Écrans types actifs, lus de la même façon par la capacité et par le placement.</summary>
internal static class AdScreenList
{
    public static async Task<IReadOnlyList<TemplateRoom>> LoadAsync(
        PortalDbContext db, CancellationToken cancellationToken)
    {
        var templates = await db.AdBreakTemplates.AsNoTracking().Where(t => t.IsActive)
            .ToListAsync(cancellationToken);
        var ids = templates.SelectMany(t => new[] { t.OpeningJingleId, t.ClosingJingleId }).Distinct().ToList();
        var jingles = await db.AudioAssets
            .Where(a => ids.Contains(a.Id) && a.Status == AudioStatus.Ready && a.DurationMs != null)
            .ToDictionaryAsync(a => a.Id, a => a.DurationMs!.Value, cancellationToken);
        return [.. templates.Select(t => new TemplateRoom(
            t,
            jingles.TryGetValue(t.OpeningJingleId, out var opening)
                && jingles.TryGetValue(t.ClosingJingleId, out var closing)
                ? (t.MaxSeconds * 1000L) - opening - closing
                : null))];
    }
}
