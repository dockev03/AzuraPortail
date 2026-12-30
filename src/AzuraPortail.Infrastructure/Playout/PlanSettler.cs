using AzuraPortail.Core.Devices;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Plays;
using AzuraPortail.Infrastructure.Devices;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Plays;
using AzuraPortail.Infrastructure.Recordings;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Playout;

/// <summary>
/// Juge les éléments d'après le journal (ADR-27) : diffusé dès que tout est prouvé ; partiel ou manqué une fois
/// la fenêtre passée et le journal relu au-delà. Une preuve tardive corrige le jugement.
/// </summary>
public sealed class PlanSettler(PortalDbContext db, JobQueue queue, TimeProvider timeProvider) : IJobHandler
{
    public const string Type = "plan.settle";

    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    /// <summary>Un son remis à Liquidsoap dans sa fenêtre peut encore attendre quelques titres.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Au-delà, un studio resté muet n'empêche plus de juger. Ses passages, gardés 30 jours, corrigeront.
    /// </summary>
    public static readonly TimeSpan StudioPatience = TimeSpan.FromHours(24);

    /// <summary>Un passage daté juste avant le jugement a pu être enregistré juste après.</summary>
    private static readonly TimeSpan _overlap = TimeSpan.FromMinutes(1);

    /// <summary>Journal lu autour d'un passage pour retrouver ses autres morceaux.</summary>
    private static readonly TimeSpan _around = TimeSpan.FromHours(2);

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        if (await db.FirstStationIdAsync(cancellationToken) is not { } stationId)
        {
            return;
        }

        await using var scope = await PlayoutLock.TakeAsync(db, stationId, cancellationToken);
        var now = timeProvider.GetUtcNow();
        var journalUntil = await db.PlayCursors
            .Where(c => c.StationId == stationId && c.Source == PlayCollector.Source)
            .Select(c => c.LastSuccessAt)
            .SingleOrDefaultAsync(cancellationToken);
        var items = await db.PlayoutItems.Include(i => i.Media)
            .Where(i => i.StationId == stationId)
            .Where(i => ((i.Status == PlayoutStatus.Planned || i.Status == PlayoutStatus.Synced)
                    && (i.DueAt <= now || db.Plays.Any(p => p.PlanItemId == i.Id)))
                || ((i.Status == PlayoutStatus.Partial || i.Status == PlayoutStatus.Missed
                        || i.Status == PlayoutStatus.Cancelled)
                    && db.Plays.Any(p => p.PlanItemId == i.Id && p.CreatedAt > i.SettledAt - _overlap)))
            .OrderBy(i => i.DueAt)
            .ToListAsync(cancellationToken);

        var hasChanges = false;
        foreach (var item in items)
        {
            hasChanges |= await SettleAsync(item, now, journalUntil, cancellationToken);
        }

        if (hasChanges)
        {
            await scope.CommitChangedAsync(queue, cancellationToken);
        }
        else
        {
            await scope.CommitAsync(cancellationToken);
        }
    }

    /// <summary>Renvoie true si le studio vient de prendre l'élément : le H24 doit le retirer.</summary>
    private async Task<bool> SettleAsync(
        PlayoutItem item,
        DateTimeOffset now,
        DateTimeOffset? journalUntil,
        CancellationToken cancellationToken)
    {
        var journal = await JournalAsync(item, cancellationToken);
        if (item.Source is PlayoutSource.VoiceTrack or PlayoutSource.Show)
        {
            journal = [.. journal.Where(p => p.Origin == PlayOrigin.H24)];
        }
        var studioStart = journal
            .Where(p => p.PlanItemId == item.Id && p.Origin == PlayOrigin.Studio)
            .Select(p => (DateTimeOffset?)p.StartedAt)
            .Min();
        var isTaken = item.StudioStartedAt is null && studioStart is not null;
        item.StudioStartedAt ??= studioStart;

        var ids = journal.Select(p => p.PlanItemId).OfType<Guid>().Distinct().ToList();
        var strict = ids.Count == 0 ? [] : await db.PlayoutItems
            .Where(i => ids.Contains(i.Id) && i.Mode == PlayoutMode.Strict)
            .Select(i => i.Id)
            .ToHashSetAsync(cancellationToken);
        var mixes = await db.VoiceMixesAsync([item], cancellationToken);
        var proof = PlayoutProof.Judge(
            item, journal, strict, await AiredMsAsync(item, cancellationToken),
            item.VoiceTrackId is { } voice ? mixes.GetValueOrDefault(voice) : null);

        var isOpen = item.Status is PlayoutStatus.Planned or PlayoutStatus.Synced;
        // La liste d'une émission déborde de son créneau : seul le titre en cours finit après. Une partie d'émission
        // enregistrée peut durer trois heures, et n'est au journal qu'une fois finie.
        var isShow = item.Source == PlayoutSource.Show;
        var closesAt = item.WindowEnd + (!isShow ? item.Duration
            : item.IsRecorded ? TimeSpan.FromMilliseconds(item.Media.Max(m => m.DurationMs))
            : TimeSpan.Zero) + Grace;
        if (item.IsRecorded)
        {
            await DeclaredTracks.WriteAsync(db, item, journal, strict, cancellationToken);
        }

        if (isShow && isOpen && !(journalUntil >= closesAt)
            && !(item.IsRecorded && proof.Status == PlayoutStatus.Aired))
        {
            // Pendant l'émission : ce qui est déjà passé se voit, le reste attend la fin.
            foreach (var (media, sound) in item.Media.OrderBy(m => m.Position).Zip(proof.Sounds))
            {
                var isHeard = sound.Status is PlayoutStatus.Aired or PlayoutStatus.Partial;
                media.Status = isHeard ? sound.Status : null;
                media.PlayedMs = isHeard ? (int)sound.Played.TotalMilliseconds : null;
            }

            return isTaken;
        }

        if (isOpen && proof.Status != PlayoutStatus.Aired
            && (!(journalUntil >= closesAt)
                || (item.Source is not (PlayoutSource.VoiceTrack or PlayoutSource.Show) && await AwaitsStudioAsync(item, closesAt, now, cancellationToken))))
        {
            return isTaken;
        }

        item.SettledAt = now;
        if (proof.Status == PlayoutStatus.Missed
            && (item.Status == PlayoutStatus.Cancelled || item.Source == PlayoutSource.Clock))
        {
            // Titre d'horloge non joué : l'heure était pleine, ou l'AutoDJ a pris le relais. Ce n'est pas un manqué.
            item.Status = PlayoutStatus.Cancelled;
            return isTaken;
        }

        item.Status = proof.Status;
        item.Interrupted = proof.Interrupted;
        foreach (var (media, sound) in item.Media.OrderBy(m => m.Position).Zip(proof.Sounds))
        {
            media.Status = sound.Status;
            media.PlayedMs = (int)sound.Played.TotalMilliseconds;
        }

        return isTaken;
    }

    /// <summary>Durée des titres de la bibliothèque selon leurs repères actuels (MUS-06). Un titre inconnu est absent.</summary>
    private async Task<Dictionary<string, int>> AiredMsAsync(PlayoutItem item, CancellationToken cancellationToken)
    {
        var refs = item.Media.Where(item.IsMusic).Select(m => m.MediaRef).ToList();
        return refs.Count == 0 ? [] : await db.TrackMedia.AsNoTracking()
            .Where(m => m.StationId == item.StationId && refs.Contains(m.MediaRef))
            .Join(db.Tracks, m => m.TrackId, t => t.Id, (m, t) => new { m.MediaRef, Track = t })
            .ToDictionaryAsync(p => p.MediaRef, p => p.Track.AiredMs, cancellationToken);
    }

    /// <summary>
    /// Élément confié au studio, ou prévu pendant un direct : le studio l'a peut-être joué sans avoir encore pu le dire. Son journal
    /// est complet quand il annonce n'avoir plus rien à envoyer, après le direct ou après la fenêtre.
    /// </summary>
    private async Task<bool> AwaitsStudioAsync(
        PlayoutItem item, DateTimeOffset closesAt, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (item.Source == PlayoutSource.Clock // Jamais confié au studio.
            || now >= closesAt + StudioPatience || !await db.Devices.AnyAsync(
            d => d.StationId == item.StationId && d.Kind == DeviceKind.AntennaLive
                && d.PairedAt != null && d.RevokedAt == null,
            cancellationToken))
        {
            return false;
        }

        var studioUntil = await db.PlayCursors
            .Where(c => c.StationId == item.StationId && c.Source == StudioJournal.Source)
            .Select(c => c.LastSuccessAt)
            .SingleOrDefaultAsync(cancellationToken);
        if (item.StudioHeldAt is not null)
        {
            // Confié : même si le direct semble fini, faute de réseau, le studio a pu le jouer.
            return !(studioUntil >= closesAt);
        }

        var ends = await db.LiveSessions
            .Where(s => s.StationId == item.StationId && s.StartedAt <= item.WindowEnd
                && (s.EndedAt == null || s.EndedAt >= item.DueAt))
            .Select(s => s.EndedAt)
            .ToListAsync(cancellationToken);
        if (ends.Count == 0)
        {
            return false;
        }

        var needed = ends.Max(end => end is { } at && at < closesAt ? at : closesAt);
        return !(studioUntil >= needed);
    }

    private async Task<List<Play>> JournalAsync(PlayoutItem item, CancellationToken cancellationToken)
    {
        var own = await db.Plays.AsNoTracking()
            .Where(p => p.StationId == item.StationId && p.PlanItemId == item.Id)
            .ToListAsync(cancellationToken);
        if (own.Count == 0)
        {
            return own;
        }

        var from = own.Min(p => p.StartedAt) - _around;
        var to = own.Max(p => p.EndedAt) + _around;
        return await db.Plays.AsNoTracking()
            .Where(p => p.StationId == item.StationId
                && (p.PlanItemId == item.Id || (p.StartedAt >= from && p.StartedAt <= to)))
            .ToListAsync(cancellationToken);
    }
}
