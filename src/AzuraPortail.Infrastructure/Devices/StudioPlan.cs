using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Plays;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Devices;

public sealed record StudioPlanView(int Version, long Revision, IReadOnlyList<StudioPlanItem> Items);

public sealed record StudioPlanItem(
    Guid Id,
    string Kind,
    string Label,
    DateTimeOffset DueAt,
    DateTimeOffset WindowEnd,
    string Mode,
    bool Locked,
    string? Intro,
    IReadOnlyList<StudioPlanMedia> Media);

public sealed record StudioPlanMedia(
    Guid Id, int Position, string Role, string Title, string? Artist, int DurationMs, string Sha256);

public sealed record StudioFile(string Path, string ContentType, string Sha256);

/// <summary>Le plan et les sons remis à AntennaLive (STU-03). Rien d'autre que ce plan n'est lisible.</summary>
public sealed class StudioPlan(PortalDbContext db, AudioStorage storage, TimeProvider timeProvider)
{
    public const int ContractVersion = 1;

    public static readonly int MaxHours = (int)PlayoutPlan.Horizon.TotalHours;

    public async Task<StudioPlanView> ReadAsync(Guid stationId, int hours, CancellationToken cancellationToken)
    {
        // Révision lue avant les éléments : au pire trop ancienne, donc corrigée à la lecture suivante.
        var revision = await db.PlayoutStates.AsNoTracking().Where(s => s.StationId == stationId)
            .Select(s => s.Revision).SingleOrDefaultAsync(cancellationToken);
        var items = await Open(stationId, TimeSpan.FromHours(hours))
            .AsNoTracking().Include(i => i.Media)
            .OrderBy(i => i.DueAt).ThenBy(i => i.Id)
            .ToListAsync(cancellationToken);

        var versionIds = items.SelectMany(i => i.Media).Select(m => m.AudioVersionId).Distinct().ToList();
        var sounds = await db.AudioVersions.AsNoTracking()
            .Where(v => versionIds.Contains(v.Id) && v.Sha256 != null)
            .Join(db.AudioAssets.IgnoreQueryFilters(), v => v.AssetId, a => a.Id,
                (v, a) => new { v.Id, v.Sha256, a.Kind })
            .ToDictionaryAsync(s => s.Id, cancellationToken);
        var itemIds = items.Select(i => i.Id).ToList();
        var intros = await db.Segments.AsNoTracking()
            .Where(s => s.PlayoutItemId != null && itemIds.Contains(s.PlayoutItemId.Value))
            .ToDictionaryAsync(s => s.PlayoutItemId!.Value, s => s.Intro, cancellationToken);

        return new(ContractVersion, revision, [.. items
            .Where(i => i.Media.All(m => m.AudioVersionId is { } id && sounds.ContainsKey(id)))
            .Select(i => new StudioPlanItem(
                i.Id,
                i.Source,
                i.Label,
                i.DueAt,
                i.WindowEnd,
                i.Mode,
                i.Source == PlayoutSource.AdBreak,
                intros.GetValueOrDefault(i.Id),
                [.. i.Media.OrderBy(m => m.Position).Select(m =>
                {
                    var sound = sounds[m.AudioVersionId!.Value];
                    return new StudioPlanMedia(
                        sound.Id, m.Position, sound.Kind, m.Title, m.Artist, m.DurationMs, sound.Sha256!);
                })]))]);
    }

    /// <summary>Fichier exact envoyé à AzuraCast. Nul si aucun élément du plan ouvert ne l'utilise.</summary>
    public async Task<StudioFile?> FindFileAsync(Guid stationId, Guid versionId, CancellationToken cancellationToken)
    {
        if (!await Open(stationId, PlayoutPlan.Horizon)
                .AnyAsync(i => i.Media.Any(m => m.AudioVersionId == versionId), cancellationToken)
            || await db.AudioVersions.AsNoTracking().SingleAsync(v => v.Id == versionId, cancellationToken)
                is not { Sha256: { } sha256 } version)
        {
            return null;
        }

        var path = storage.SourcePath(version);
        return File.Exists(path) ? new(path, ContentType(version.Format), sha256) : null;
    }

    /// <summary>
    /// Ce qui peut encore commencer. Un élément déjà passé en H24 n'y est plus, même avant son jugement.
    /// Les sons des horloges musicales restent dans AzuraCast.
    /// </summary>
    private IQueryable<PlayoutItem> Open(Guid stationId, TimeSpan horizon)
    {
        var now = timeProvider.GetUtcNow();
        var to = now + horizon;
        return db.PlayoutItems.Where(i => i.StationId == stationId
            && (i.Status == PlayoutStatus.Planned || i.Status == PlayoutStatus.Synced)
            && i.Source != PlayoutSource.Clock
            && i.WindowEnd > now && i.DueAt < to
            && !db.Plays.Any(p => p.PlanItemId == i.Id && p.Origin == PlayOrigin.H24));
    }

    private static string ContentType(string? format) => format switch
    {
        "mp3" => "audio/mpeg",
        "wav" => "audio/wav",
        "flac" => "audio/flac",
        "aac" => "audio/aac",
        "ogg" => "audio/ogg",
        _ => "application/octet-stream",
    };
}
