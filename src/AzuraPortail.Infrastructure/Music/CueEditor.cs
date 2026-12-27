using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Music;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.OnAir;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Music;

/// <param name="Points">Relus à l'instant dans AzuraCast, sauf si <paramref name="Error"/> est renseigné.</param>
/// <param name="AmplifyDb">Gain écrit dans AzuraCast.</param>
/// <param name="GainDb">Gain que le portail poserait sous AutoCue. Nul : volume pas encore mesuré, ou illisible.</param>
/// <param name="AutoCue">Nul : inconnu, plugin muet ou trop ancien.</param>
/// <param name="Queued">Déjà choisi par l'AutoDJ : ce passage-là peut garder les anciens points.</param>
/// <param name="Error">Code de l'échec : les points montrés sont ceux de la dernière synchronisation.</param>
public sealed record CueSheet(
    CuePoints Points,
    int LengthMs,
    double? AmplifyDb,
    double? GainDb,
    bool? AutoCue,
    bool Queued,
    LibrarySoundStatus? Sound,
    string? Error);

/// <summary>
/// Points de repère d'un titre (MUS-06, ADR-58). AzuraCast fait foi pour l'entrée, la sortie, les fondus et
/// l'enchaînement : relu avant d'écrire, pour ne pas écraser un changement, puis après, car il accepte tout.
/// </summary>
public sealed class CueEditor(
    PortalDbContext db,
    IAzuraCastClient azuraCast,
    IAzuraCastPluginClient plugin,
    OnAirCache onAir,
    LibrarySounds sounds,
    AuditLog audit)
{
    private const string Amplify = "amplify";

    public async Task<CueSheet?> ReadAsync(Guid id, CancellationToken cancellationToken)
    {
        if (await db.Tracks.AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, cancellationToken) is not { } track)
        {
            return null;
        }

        if (IsGone(track))
        {
            return new(track.Cues, track.LengthMs, null, null, null, false, null, LibraryErrors.Retired);
        }

        var (points, amplify, error) = (track.Cues, default(double?), default(string));
        try
        {
            var file = await azuraCast.GetFileAsync(track.AzuraCastId, cancellationToken);
            if (IsSameFile(file, track))
            {
                (points, amplify) = (Merge(file, track), file.ExtraMetadata?.Amplify);
            }
            else
            {
                error = LibraryErrors.Changed;
            }
        }
        catch (AzuraCastException exception)
        {
            error = exception.Code;
        }

        var sound = await sounds.PrepareAsync(track, cancellationToken);
        var queue = await onAir.Queue.GetAsync(plugin.GetQueueAsync, cancellationToken);
        var isQueued = queue.Error is null
            && queue.Value?.Items.Any(i => i.Title == track.Title && i.Artist == track.Artist) == true;
        return new(
            points, track.LengthMs, amplify, CuePoints.AutoCueGain(sound.Lufs), await AutoCueAsync(cancellationToken),
            isQueued, sound.Status, error);
    }

    /// <param name="seen">Points affichés à l'ouverture : s'ils ont changé dans AzuraCast, rien n'est écrit.</param>
    public async Task<string?> SaveAsync(
        Guid stationId, Guid id, CuePoints next, CuePoints seen, CancellationToken cancellationToken)
    {
        var autoCue = await AutoCueAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LibraryLock.TakeAsync(db, cancellationToken);
        var track = await db.Tracks
            .SingleOrDefaultAsync(t => t.StationId == stationId && t.Id == id, cancellationToken);
        if (track is null)
        {
            return LibraryErrors.NotFound;
        }

        if (IsGone(track))
        {
            return LibraryErrors.Retired;
        }

        try
        {
            var file = await azuraCast.GetFileAsync(track.AzuraCastId, cancellationToken);
            var before = Merge(file, track);
            if (!IsSameFile(file, track) || before != seen)
            {
                return LibraryErrors.Changed;
            }

            if (!next.IsValidFor(track.LengthMs))
            {
                return LibraryErrors.InvalidCues;
            }

            var changes = Changes(before, next);
            var amplify = file.ExtraMetadata?.Amplify;
            if (autoCue == true)
            {
                // Un seul repère saisi coupe AutoCue pour ce titre, gain compris : sans cela, il sort trop fort ou
                // trop bas. Sans repère, AutoCue reprend la main, et le gain posé par le portail s'en va.
                var sound = await sounds.PrepareAsync(track, cancellationToken);
                var gain = CuePoints.AutoCueGain(sound.Lufs);
                if (next.HasAirPoint && amplify is null)
                {
                    if (sound.Status == LibrarySoundStatus.Preparing)
                    {
                        await transaction.CommitAsync(cancellationToken); // Garde la demande de préparation.
                        return LibraryErrors.SoundPending;
                    }

                    if (gain is not null)
                    {
                        changes[Amplify] = gain;
                    }
                }
                else if (changes.Count > 0 && !next.HasAirPoint && amplify is not null && amplify == gain)
                {
                    changes[Amplify] = null;
                }
            }

            if (changes.Count > 0)
            {
                await azuraCast.UpdateCuesAsync(track.AzuraCastId, changes, cancellationToken);
                var written = await azuraCast.GetFileAsync(track.AzuraCastId, cancellationToken);
                if ((written.ExtraMetadata ?? new()).ToPoints() != next.ForAir())
                {
                    return LibraryErrors.CuesNotApplied;
                }
            }

            if (before != next || changes.Count > 0)
            {
                track.Cues = next;
                var after = changes.TryGetValue(Amplify, out var sent) ? sent : amplify;
                audit.Add(
                    stationId, AuditActions.TrackCuesChanged, "track", track.Id, LibraryText.Label(track),
                    View(before, amplify), View(next, after));
            }
        }
        catch (AzuraCastException exception)
        {
            return exception.Code;
        }

        // Écrit dans AzuraCast : enregistré ici même si la demande est abandonnée.
        await db.SaveChangesAsync(CancellationToken.None);
        await transaction.CommitAsync(CancellationToken.None);
        return null;
    }

    private async Task<bool?> AutoCueAsync(CancellationToken cancellationToken)
    {
        var health = await onAir.Plugin.GetAsync(plugin.GetHealthAsync, cancellationToken);
        return health.Error is null ? health.Value?.AutoCue : null;
    }

    private static bool IsGone(Track track) => track.RetiredAt is not null || track.MissingSince is not null;

    private static bool IsSameFile(AzuraCastMedia file, Track track) =>
        file.UniqueId == track.MediaRef && (int)Math.Round(file.Length * 1000) == track.LengthMs;

    private static CuePoints Merge(AzuraCastMedia file, Track track) =>
        (file.ExtraMetadata ?? new()).ToPoints() with
        {
            IntroEndMs = track.IntroEndMs,
            OutroStartMs = track.OutroStartMs,
        };

    /// <summary>Les seuls points d'antenne qui changent. AzuraCast garde ceux qui ne sont pas envoyés.</summary>
    private static Dictionary<string, double?> Changes(CuePoints before, CuePoints next)
    {
        var changes = new Dictionary<string, double?>();
        foreach (var (name, old, value) in new[]
        {
            ("cue_in", before.CueInMs, next.CueInMs),
            ("cue_out", before.CueOutMs, next.CueOutMs),
            ("fade_in", before.FadeInMs, next.FadeInMs),
            ("fade_out", before.FadeOutMs, next.FadeOutMs),
            ("cross_start_next", before.StartNextMs, next.StartNextMs),
        })
        {
            if (old != value)
            {
                changes[name] = value / 1000.0;
            }
        }

        return changes;
    }

    private static object View(CuePoints points, double? amplify) => new
    {
        points.CueInMs,
        points.CueOutMs,
        points.FadeInMs,
        points.FadeOutMs,
        points.StartNextMs,
        points.IntroEndMs,
        points.OutroStartMs,
        AmplifyDb = amplify,
    };
}
