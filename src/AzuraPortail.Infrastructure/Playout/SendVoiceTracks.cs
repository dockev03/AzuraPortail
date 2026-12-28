using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Music;
using AzuraPortail.Core.Playout;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AzuraPortail.Infrastructure.Playout;

/// <summary>Prépare les interventions dans le même horizon que les autres éléments du plan.</summary>
public sealed partial class SendVoiceTracks(
    PortalDbContext db, PlayoutSounds sounds, PlayoutPlan plan, TimeProvider time, ILogger<SendVoiceTracks> logger) : IJobHandler
{
    public const string Type = "voice_track.send";
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);
    internal static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        if (await db.FirstStationIdAsync(cancellationToken) is not { } stationId)
        {
            return;
        }

        var clock = await VoiceTrackService.ClockAsync(db, stationId, time, cancellationToken);
        var now = time.GetUtcNow();
        var horizon = now + PlayoutPlan.Horizon;
        var lastDate = clock.DateOf(horizon);
        var voices = await db.VoiceTracks.AsNoTracking().Where(v => v.StationId == stationId
            && v.CancelledAt == null && v.ValidTo >= clock.Today && v.Date <= lastDate).ToListAsync(cancellationToken);

        foreach (var voice in voices)
        {
            db.ChangeTracker.Clear();
            var validUntil = clock.Resolve(voice.ValidTo.AddDays(1), TimeOnly.MinValue).Utc;
            var occurrences = voice.Occurrences(clock, now, horizon).ToArray();
            if (occurrences.Length == 0)
            {
                continue;
            }

            try
            {
                await SendAsync(voice, occurrences, validUntil, cancellationToken);
            }
            catch (Exception exception) when (exception is AzuraCastException or PlayoutException or IOException)
            {
                var code = exception switch
                {
                    AzuraCastException azuraCast => azuraCast.Code,
                    PlayoutException playout => playout.Code,
                    _ => "audio_unavailable",
                };
                LogUnavailable(voice.Id, code);
            }
        }
    }

    private async Task SendAsync(
        VoiceTrack voice, DateTimeOffset[] occurrences, DateTimeOffset validUntil, CancellationToken cancellationToken)
    {
        var existing = await db.PlayoutItems.Where(i => i.VoiceTrackId == voice.Id && occurrences.Contains(i.DueAt))
            .Select(i => i.DueAt).ToListAsync(cancellationToken);
        var pending = occurrences.Except(existing).ToArray();
        if (pending.Length == 0)
        {
            return;
        }

        var asset = await db.AudioAssets.AsNoTracking().SingleOrDefaultAsync(
            a => a.Id == voice.AudioAssetId && a.Status == AudioStatus.Ready, cancellationToken);
        var version = await db.AudioVersions.SingleOrDefaultAsync(v => v.Id == voice.AudioVersionId, cancellationToken);
        var artist = await db.Shows.Where(s => s.Id == voice.ShowId && s.IsActive)
            .Select(s => s.Name).SingleOrDefaultAsync(cancellationToken);
        if (asset is null || asset.ExpiresAt <= pending[0] || version?.DurationMs is null || artist is null
            || await VoiceTrackService.IsHeldBackAsync(db, asset.Id, cancellationToken))
        {
            return;
        }

        // Un titre retiré part quand même dans le plan : AzuraCast le refuse, ce qui écarte l'élément et prévient.
        if (await SongsAsync(voice, cancellationToken) is not { } songs)
        {
            return;
        }

        var sound = await sounds.SendAsync(version, asset, artist, cancellationToken);
        PlayoutSound[] media = songs is [var previous, var next] ? [previous, sound, next] : [sound];
        await using var scope = await PlayoutLock.TakeAsync(db, voice.StationId, cancellationToken);
        if (!await db.VoiceTracks.AnyAsync(v => v.Id == voice.Id && v.CancelledAt == null, cancellationToken))
        {
            return;
        }

        var current = await db.AudioAssets.AsNoTracking().SingleOrDefaultAsync(
            a => a.Id == asset.Id && a.Status == AudioStatus.Ready, cancellationToken);
        // Relu sous verrou : la chronique de ce son a pu être refusée pendant l'envoi.
        if (current is null || await VoiceTrackService.IsHeldBackAsync(db, asset.Id, cancellationToken))
        {
            return;
        }

        var cutoff = current.ExpiresAt is { } expires && expires < validUntil ? expires : validUntil;
        foreach (var dueAt in pending)
        {
            var end = dueAt + Window < cutoff ? dueAt + Window : cutoff.AddSeconds(-1);
            if (dueAt <= time.GetUtcNow() || end < dueAt
                || await db.PlayoutItems.AnyAsync(i => i.VoiceTrackId == voice.Id && i.DueAt == dueAt, cancellationToken))
            {
                continue;
            }

            await plan.PublishAsync(voice.StationId,
                new(PlayoutSource.VoiceTrack, voice.Title, dueAt, end, PlayoutMode.Soft, media, voice.Id), cancellationToken);
        }

        await scope.CommitAsync(cancellationToken);
    }

    /// <summary>Titres avant et après la voix. Vide : voix seule. Nul : un titre n'a plus de durée connue.</summary>
    private async Task<PlayoutSound[]?> SongsAsync(VoiceTrack voice, CancellationToken cancellationToken)
    {
        if (voice is not { PreviousTrackId: { } previousId, NextTrackId: { } nextId })
        {
            return [];
        }

        var tracks = await db.Tracks.AsNoTracking().Where(t => t.Id == previousId || t.Id == nextId)
            .ToDictionaryAsync(t => t.Id, cancellationToken);
        Track[] pair = [tracks[previousId], tracks[nextId]];
        return pair.All(t => t.AiredMs > 0)
            ? [.. pair.Select(t => new PlayoutSound(
                t.MediaRef, t.Title.Length > 0 ? t.Title : t.Path, t.Artist.Length > 0 ? t.Artist : null,
                TimeSpan.FromMilliseconds(t.AiredMs)))]
            : null;
    }

    [LoggerMessage(LogLevel.Warning, "Intervention {VoiceId} non envoyée dans le plan : {Code}.")]
    private partial void LogUnavailable(Guid voiceId, string code);
}
