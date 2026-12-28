using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Core.Segments;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Schedules;
using AzuraPortail.Infrastructure.Segments;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Playout;

public sealed record VoiceTrackRequest(Guid SoundId, DateOnly Date, TimeOnly Time, DateOnly ValidTo, DayOfWeek[]? Days,
    Guid? PreviousTrackId = null, Guid? NextTrackId = null, VoiceMix? Mix = null);

/// <param name="DelaysAds">Un écran publicitaire tombe pendant l'enchaînement : il attendra la fin, ou le coupera.</param>
public sealed record VoiceTrackCheck(bool ScheduledLive, DateTimeOffset FirstOccurrence, bool DelaysAds = false);

public sealed class VoiceTrackService(
    PortalDbContext db, ScheduleService schedules, AuditLog audit, PlayoutPlan plan, JobQueue jobs, TimeProvider time)
{
    public const string Invalid = "voice_track_invalid";
    public const string Expired = "voice_track_expired";
    public const string SongUnavailable = "voice_track_song_unavailable";
    public const string MixInvalid = "voice_track_mix_invalid";
    public const string SongsForbidden = "voice_track_songs_forbidden";
    public const string NotApproved = "voice_track_sound_not_approved";

    /// <summary>
    /// Une intervention se programme sans validation (ADR-40), sauf avec le son d'une chronique refusée ou en
    /// attente. Une chronique refusée puis retirée reste refusée.
    /// </summary>
    internal static Task<bool> IsHeldBackAsync(PortalDbContext db, Guid soundId, CancellationToken cancellationToken) =>
        db.Segments.AnyAsync(
            s => s.AudioAssetId == soundId
                && (s.Status == SegmentStatus.Submitted || s.Status == SegmentStatus.Rejected
                    || (s.Status == SegmentStatus.Withdrawn && s.RejectionReason != null)),
            cancellationToken);

    public static bool CanSchedule(SegmentActor actor, Guid showId) =>
        actor.Rights.Allows(PortalAction.SubmitSegments, AccessLevel.Write, showId);

    /// <summary>Choisir deux titres demande aussi de voir la bibliothèque.</summary>
    public static bool CanChain(SegmentActor actor) =>
        actor.Rights.AllowsSomewhere(PortalAction.MusicLibrary, AccessLevel.Read);

    public async Task<SegmentResult<VoiceTrackCheck>> CheckAsync(
        SegmentActor actor, VoiceTrackRequest request, CancellationToken cancellationToken)
    {
        if (await SoundAsync(actor, request.SoundId, cancellationToken) is not { } sound)
        {
            return SegmentResult<VoiceTrackCheck>.Fail(PlayoutErrors.NotFound);
        }

        return await CheckRequestAsync(actor, request, sound, cancellationToken);
    }

    public async Task<SegmentResult<VoiceTrack>> CreateAsync(
        SegmentActor actor, VoiceTrackRequest request, CancellationToken cancellationToken)
    {
        if (await SoundAsync(actor, request.SoundId, cancellationToken) is not { } sound)
        {
            return SegmentResult<VoiceTrack>.Fail(PlayoutErrors.NotFound);
        }

        await using var scope = await PlayoutLock.TakeAsync(db, sound.StationId, cancellationToken);
        var current = await SoundAsync(actor, request.SoundId, cancellationToken);
        if (current is null)
        {
            return SegmentResult<VoiceTrack>.Fail(PlayoutErrors.NotFound);
        }

        var check = await CheckRequestAsync(actor, request, current, cancellationToken);
        if (check.Error is { } error)
        {
            return SegmentResult<VoiceTrack>.Fail(error);
        }

        var voice = new VoiceTrack
        {
            StationId = current.StationId,
            ShowId = current.ShowId!.Value,
            AudioAssetId = current.Id,
            AudioVersionId = current.CurrentVersionId!.Value,
            Title = current.Title[..Math.Min(PlayoutRules.MaxLabelLength, current.Title.Length)],
            Date = request.Date,
            Time = request.Time,
            ValidTo = request.ValidTo,
            Days = request.Days?.Distinct().Order().ToArray() ?? [],
            PreviousTrackId = request.PreviousTrackId,
            NextTrackId = request.NextTrackId,
            Mix = request.Mix,
        };
        db.VoiceTracks.Add(voice);
        audit.Add(voice.StationId, AuditActions.VoiceTrackScheduled, "voice_track", voice.Id, voice.Title,
            after: new
            {
                voice.ShowId,
                voice.AudioVersionId,
                voice.Date,
                voice.Time,
                voice.ValidTo,
                voice.Days,
                voice.PreviousTrackId,
                voice.NextTrackId,
                voice.Mix,
            });
        await jobs.EnqueueAsync(SendVoiceTracks.Type, new { }, voice.StationId, cancellationToken: cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return SegmentResult<VoiceTrack>.Ok(voice);
    }

    public async Task<bool> CancelAsync(SegmentActor actor, Guid id, CancellationToken cancellationToken)
    {
        var voice = await db.VoiceTracks.AsNoTracking().SingleOrDefaultAsync(v => v.Id == id, cancellationToken);
        if (voice is null || await SoundAsync(actor, voice.AudioAssetId, cancellationToken) is null)
        {
            return false;
        }

        await using var scope = await PlayoutLock.TakeAsync(db, voice.StationId, cancellationToken);
        var current = await db.VoiceTracks.SingleAsync(v => v.Id == id, cancellationToken);
        if (current.CancelledAt is null)
        {
            await WithdrawAsync(OpenItems().Where(i => i.VoiceTrackId == id), cancellationToken);
            current.CancelledAt = time.GetUtcNow();
            audit.Add(current.StationId, AuditActions.VoiceTrackCancelled, "voice_track", current.Id, current.Title);
        }
        await scope.CommitAsync(cancellationToken);
        return true;
    }

    /// <summary>Retire du plugin ce que la nouvelle validité audio ne permet plus.</summary>
    public async Task SoundChangedAsync(AudioAsset asset, bool removed, CancellationToken cancellationToken)
    {
        await using var scope = await PlayoutLock.TakeAsync(db, asset.StationId, cancellationToken);
        var tracks = db.VoiceTracks.Where(v => v.AudioAssetId == asset.Id && v.CancelledAt == null);
        var open = OpenItems().Where(i => tracks.Any(v => v.Id == i.VoiceTrackId));
        if (removed)
        {
            await WithdrawAsync(open, cancellationToken);
            await tracks.ExecuteUpdateAsync(
                update => update.SetProperty(v => v.CancelledAt, time.GetUtcNow()), cancellationToken);
        }
        else if (asset.ExpiresAt is { } expiry)
        {
            await WithdrawAsync(open.Where(i => i.DueAt >= expiry), cancellationToken);
            var clipped = await open.Where(i => i.DueAt < expiry && i.WindowEnd >= expiry)
                .Include(i => i.Media).ToListAsync(cancellationToken);
            foreach (var item in clipped)
            {
                var end = expiry.AddSeconds(-1);
                if (end < item.DueAt || end <= time.GetUtcNow())
                {
                    await plan.CancelAsync(item.StationId, item.Id, cancellationToken);
                    continue;
                }

                var sounds = item.Media.Select(m => new PlayoutSound(
                    m.MediaRef, m.Title, m.Artist, TimeSpan.FromMilliseconds(m.DurationMs), m.AudioVersionId)).ToArray();
                await plan.ReplaceAsync(item.StationId, item.Id, new(
                    item.Source, item.Label, item.DueAt, end, item.Mode, sounds, item.VoiceTrackId), cancellationToken);
            }
        }
        await scope.CommitAsync(cancellationToken);
    }

    private IQueryable<PlayoutItem> OpenItems()
    {
        var now = time.GetUtcNow();
        return db.PlayoutItems.Where(i => i.Source == PlayoutSource.VoiceTrack && i.WindowEnd > now
            && (i.Status == PlayoutStatus.Planned || i.Status == PlayoutStatus.Synced));
    }

    private async Task WithdrawAsync(IQueryable<PlayoutItem> items, CancellationToken cancellationToken)
    {
        foreach (var item in await items.ToListAsync(cancellationToken))
        {
            await plan.CancelAsync(item.StationId, item.Id, cancellationToken);
        }
    }

    internal async Task<AudioAsset?> SoundAsync(SegmentActor actor, Guid id, CancellationToken cancellationToken)
    {
        var sound = await db.AudioAssets.AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == id && a.Kind == AudioKind.Segment && a.Status == AudioStatus.Ready
                && a.CurrentVersionId != null, cancellationToken);
        return sound?.ShowId is { } showId && CanSchedule(actor, showId)
            && (sound.OwnerId == actor.UserId || SegmentService.CanPlaceStrict(actor, showId)) ? sound : null;
    }

    private async Task<SegmentResult<VoiceTrackCheck>> CheckRequestAsync(
        SegmentActor actor, VoiceTrackRequest request, AudioAsset sound, CancellationToken cancellationToken)
    {
        if (await IsHeldBackAsync(db, sound.Id, cancellationToken))
        {
            return SegmentResult<VoiceTrackCheck>.Fail(NotApproved);
        }

        var (previous, next) = (request.PreviousTrackId, request.NextTrackId);
        if (!VoiceTrack.IsValidChain(previous, next, request.Days ?? []) || (previous is null && request.Mix is not null))
        {
            return SegmentResult<VoiceTrackCheck>.Fail(Invalid);
        }

        var timing = await CheckTimingAsync(request, sound, cancellationToken);
        if (previous is null || timing.Value is not { } check)
        {
            return timing;
        }

        if (!CanChain(actor))
        {
            return SegmentResult<VoiceTrackCheck>.Fail(SongsForbidden);
        }

        var songs = await db.Tracks.AsNoTracking()
            .Where(t => t.StationId == sound.StationId && (t.Id == previous || t.Id == next)
                && t.RetiredAt == null && t.MissingSince == null)
            .ToListAsync(cancellationToken);
        if (songs.Count != 2 || songs.Any(t => t.AiredMs <= 0))
        {
            return SegmentResult<VoiceTrackCheck>.Fail(SongUnavailable);
        }

        var voiceMs = await db.AudioVersions.Where(v => v.Id == sound.CurrentVersionId)
            .Select(v => v.DurationMs).SingleAsync(cancellationToken) ?? 0;
        if (request.Mix?.IsValidFor(Played(previous), voiceMs, Played(next)) == false)
        {
            return SegmentResult<VoiceTrackCheck>.Fail(MixInvalid);
        }

        // Au plus long : les trois sons à la suite, quand la superposition est impossible au moment de jouer.
        var latestEnd = check.FirstOccurrence + SendVoiceTracks.Window
            + TimeSpan.FromMilliseconds(songs.Sum(t => (long)t.AiredMs) + voiceMs);
        var delaysAds = await db.AdBreaks.AnyAsync(
            b => b.StationId == sound.StationId && b.Issue == null
                && b.DueAt >= check.FirstOccurrence && b.DueAt < latestEnd, cancellationToken);
        return SegmentResult<VoiceTrackCheck>.Ok(check with { DelaysAds = delaysAds });

        int Played(Guid? id)
        {
            var song = songs.Single(t => t.Id == id);
            return song.Cues.PlayedMs(song.LengthMs);
        }
    }

    private async Task<SegmentResult<VoiceTrackCheck>> CheckTimingAsync(
        VoiceTrackRequest request, AudioAsset sound, CancellationToken cancellationToken)
    {
        var days = request.Days ?? [];
        if (request.Date == default || request.ValidTo < request.Date || request.ValidTo == DateOnly.MaxValue
            || days.Any(day => !Enum.IsDefined(day)) || request.Time.Ticks % TimeSpan.TicksPerMinute != 0)
        {
            return SegmentResult<VoiceTrackCheck>.Fail(Invalid);
        }

        var clock = await ClockAsync(db, sound.StationId, time, cancellationToken);
        var first = clock.Resolve(request.Date, request.Time).Utc;
        var now = clock.UtcNow;
        if ((days.Length == 0 && first <= now) || sound.ExpiresAt <= now)
        {
            return SegmentResult<VoiceTrackCheck>.Fail(Expired);
        }

        var end = clock.Resolve(request.ValidTo.AddDays(1), TimeOnly.MinValue).Utc;
        if (sound.ExpiresAt is { } expires && expires < end)
        {
            end = expires;
        }

        IEnumerable<DateTimeOffset> occurrences = days.Length == 0
            ? first < end ? [first] : []
            : new WeeklyRecurrence(days, request.Time, request.Date, request.ValidTo)
                .Occurrences(clock, now, end).Select(o => o.Utc);
        using var dates = occurrences.GetEnumerator();
        if (!dates.MoveNext())
        {
            return SegmentResult<VoiceTrackCheck>.Fail(Expired);
        }

        first = dates.Current;
        var schedule = (await schedules.PublishedAsync(cancellationToken))?.ToContent();
        var live = false;
        if (schedule is not null)
        {
            // Borne l'examen : la fin de validité est libre et peut être très lointaine.
            var checkedUntil = now.AddYears(1);
            do
            {
                live = ScheduleRules.BlockAt(schedule, clock, dates.Current)?.Kind == ScheduleKind.Live;
            } while (!live && dates.MoveNext() && dates.Current < checkedUntil);
        }
        return SegmentResult<VoiceTrackCheck>.Ok(new(live, first));
    }

    internal static async Task<StationClock> ClockAsync(
        PortalDbContext db, Guid stationId, TimeProvider time, CancellationToken cancellationToken) =>
        StationClock.TryCreate(await db.Stations.Where(s => s.Id == stationId)
            .Select(s => s.TimeZone).SingleAsync(cancellationToken), time)!;
}
