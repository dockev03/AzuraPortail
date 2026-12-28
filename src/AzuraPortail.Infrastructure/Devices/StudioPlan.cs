using AzuraPortail.Core;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Plays;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using AzuraPortail.Infrastructure.Rundowns;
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
    string? Air,
    string? Intro,
    IReadOnlyList<StudioPlanMedia> Media);

/// <summary>Qui passe un écran : jamais les deux (ADR-46).</summary>
public static class StudioAir
{
    public const string Studio = "studio";
    public const string H24 = "h24";
}

public sealed record StudioPlanMedia(
    Guid Id, int Position, string Role, string Title, string? Artist, int DurationMs, string Sha256,
    DateTimeOffset? ExpiresAt);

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
                (v, a) => new { v.Id, v.Sha256, a.Kind, a.ExpiresAt })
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
                i.Source != PlayoutSource.AdBreak ? null : i.StudioHeldAt is null ? StudioAir.H24 : StudioAir.Studio,
                intros.GetValueOrDefault(i.Id),
                [.. i.Media.OrderBy(m => m.Position).Select(m =>
                {
                    var sound = sounds[m.AudioVersionId!.Value];
                    return new StudioPlanMedia(
                        sound.Id, m.Position, sound.Kind, m.Title, m.Artist, m.DurationMs, sound.Sha256!,
                        sound.ExpiresAt);
                })]))]);
    }

    /// <summary>Chroniques et secours qui peuvent encore commencer, parmi les éléments donnés.</summary>
    public async Task<HashSet<Guid>> OpenItemsAsync(
        Guid stationId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        [.. await Open(stationId, PlayoutPlan.Horizon).Where(i => ids.Contains(i.Id)).Select(i => i.Id)
            .ToListAsync(cancellationToken)];

    /// <summary>
    /// Sons qu'un conducteur peut remettre au studio hors du plan : jingles et sons propres à une émission. Le son
    /// d'une chronique n'en fait jamais partie : il ne part que validé, donc par le plan (STU-04).
    /// </summary>
    public IQueryable<AudioAsset> FreeSounds()
    {
        var now = timeProvider.GetUtcNow();
        return db.AudioAssets.AsNoTracking().Where(a => a.Status == AudioStatus.Ready
            && a.CurrentVersionId != null && a.Sha256 != null && a.DurationMs != null
            && (a.ExpiresAt == null || a.ExpiresAt > now)
            && (a.Kind == AudioKind.Jingle
                || (db.Shows.IgnoreQueryFilters().Any(s => s.Id == a.ShowId && s.Kind == ShowKind.Program)
                    && !db.Segments.IgnoreQueryFilters().Any(s => s.AudioAssetId == a.Id))));
    }

    /// <summary>
    /// Fichier exact d'un son du plan, ou d'un son libre posé dans un conducteur proposé. Nul sinon.
    /// </summary>
    public async Task<StudioFile?> FindFileAsync(Guid stationId, Guid versionId, CancellationToken cancellationToken)
    {
        var planned = await Open(stationId, PlayoutPlan.Horizon)
            .AnyAsync(i => i.Media.Any(m => m.AudioVersionId == versionId), cancellationToken);
        if ((!planned && !await InRundownAsync(stationId, versionId, cancellationToken))
            || await db.AudioVersions.AsNoTracking().SingleAsync(v => v.Id == versionId, cancellationToken)
                is not { Sha256: { } sha256 } version)
        {
            return null;
        }

        var path = storage.SourcePath(version);
        return File.Exists(path) ? new(path, ContentType(version.Format), sha256) : null;
    }

    private async Task<bool> InRundownAsync(Guid stationId, Guid versionId, CancellationToken cancellationToken)
    {
        var zone = await db.Stations.Where(s => s.Id == stationId).Select(s => s.TimeZone)
            .SingleAsync(cancellationToken);
        var first = StationClock.TryCreate(zone, timeProvider)!.Today.AddDays(-1);
        var last = first.AddDays(RundownService.ListedDays - 1);
        var sounds = FreeSounds().Where(a => a.CurrentVersionId == versionId);
        return await db.RundownItems.AnyAsync(
            i => sounds.Any(a => a.Id == i.AudioAssetId)
                && db.Rundowns.Any(r => r.Id == i.RundownId && r.Date >= first && r.Date <= last),
            cancellationToken);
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
            && i.Source != PlayoutSource.Clock && i.Source != PlayoutSource.VoiceTrack
            && i.Source != PlayoutSource.Show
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
