using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Music;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Notifications;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using AzuraPortail.Infrastructure.Schedules;
using AzuraPortail.Infrastructure.Texts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AzuraPortail.Infrastructure.Music;

/// <summary>
/// Met les émissions préparées à l'antenne (VT-08) : chaque liste des 48 h à venir est un élément du plan, tenu à
/// jour jusqu'à <see cref="PreparedShow.Settled"/> avant l'heure. Suit ensuite l'état donné par AzuraCast et
/// prévient si l'émission ne passe pas, s'arrête, ou perd une voix.
/// </summary>
public sealed partial class SendPreparedShows(
    PortalDbContext db, PlayoutSounds sounds, PlayoutPlan plan, ScheduleService schedules, ClockPlanner planner,
    IAzuraCastPluginClient plugin, NotificationService notifications, TimeProvider time,
    ILogger<SendPreparedShows> logger) : IJobHandler
{
    public const string Type = "prepared_show.send";
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    /// <summary>Le plugin prend une émission en charge trois minutes avant son heure.</summary>
    private static readonly TimeSpan _notice = TimeSpan.FromMinutes(3);

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        if (await db.FirstStationIdAsync(cancellationToken) is not { } stationId)
        {
            return;
        }

        await SendAsync(stationId, cancellationToken);
        await FollowAsync(stationId, cancellationToken);
        await ReportAsync(stationId, cancellationToken);
    }

    private async Task SendAsync(Guid stationId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var until = now + PlayoutPlan.Horizon;
        var lists = await db.PreparedShows.AsNoTracking().Include(s => s.Items)
            .Where(s => s.StationId == stationId && s.StartsAt > now && s.StartsAt < until)
            .OrderBy(s => s.StartsAt)
            .ToListAsync(cancellationToken);
        if (lists.Count == 0)
        {
            return;
        }

        var clock = await VoiceTrackService.ClockAsync(db, stationId, time, cancellationToken);
        var content = (await schedules.PublishedAsync(cancellationToken))?.ToContent();
        var blocks = content is null ? []
            : ScheduleRules.Airings(content, clock, clock.Today, clock.DateOf(until)).ToList();
        var changed = false;
        foreach (var list in lists)
        {
            db.ChangeTracker.Clear();
            try
            {
                changed |= await SendAsync(list, blocks.Exists(list.IsIn), cancellationToken);
            }
            catch (PlayoutException exception)
            {
                // Déjà pris par AzuraCast, ou plugin injoignable : nouvel essai au passage suivant.
                LogNotSent(list.Id, exception.Code);
            }
        }

        if (changed)
        {
            await planner.RequestAsync(stationId, cancellationToken);
        }
    }

    /// <summary>Renvoie true si le créneau vient d'être pris ou rendu à l'AutoDJ.</summary>
    private async Task<bool> SendAsync(PreparedShow list, bool isInGrid, CancellationToken cancellationToken)
    {
        var label = await LabelAsync(list, cancellationToken);
        var media = isInGrid ? await MediaAsync(list, cancellationToken) : [];

        await using var scope = await PlayoutLock.TakeAsync(db, list.StationId, cancellationToken);
        var now = time.GetUtcNow();
        var current = await db.PreparedShows.SingleOrDefaultAsync(s => s.Id == list.Id, cancellationToken);
        if (current is null || current.Revision != list.Revision || current.StartsAt <= now)
        {
            return false; // Changée ou supprimée pendant l'envoi des sons.
        }

        var item = await db.PlayoutItems.Include(i => i.Media).SingleOrDefaultAsync(
            i => i.PreparedShowId == list.Id && i.Status != PlayoutStatus.Cancelled, cancellationToken);
        var hold = !isInGrid ? PreparedHold.Slot
            : media.Count == 0 ? PreparedHold.Empty
            : item?.Issue is not null ? PreparedHold.Plugin
            : null;
        var changed = false;
        if (item is null || PreparedShow.CanEdit(current.StartsAt, now))
        {
            if (media.Count == 0)
            {
                if (item is not null)
                {
                    await plan.CancelAsync(list.StationId, item.Id, cancellationToken);
                    changed = true;
                }
            }
            else
            {
                var request = new PlayoutRequest(
                    PlayoutSource.Show, label, list.StartsAt, list.EndsAt, PlayoutMode.Soft, media,
                    PreparedShowId: list.Id);
                if (item is null)
                {
                    await plan.PublishAsync(list.StationId, request, cancellationToken);
                    changed = true;
                }
                else if (!IsSame(item, request))
                {
                    await plan.ReplaceAsync(list.StationId, item.Id, request, cancellationToken);
                    changed = true;
                }
            }
        }

        if (current.Hold != hold)
        {
            // Rendu à l'AutoDJ, ou repris : les heures types du créneau suivent.
            changed = true;
            current.Hold = hold;
            if (hold is not null)
            {
                await NotifyAsync(current, NotificationType.PreparedHeld, label,
                    ServerTexts.Get($"prepared.hold.{hold}"), cancellationToken);
            }
        }

        await scope.CommitAsync(cancellationToken);
        return changed;
    }

    /// <summary>
    /// Sons à diffuser. Un titre indisponible et une voix inutilisable, ou qui n'est plus entre ses deux titres, sont
    /// laissés de côté : le reste passe.
    /// </summary>
    private async Task<List<PlayoutSound>> MediaAsync(PreparedShow list, CancellationToken cancellationToken)
    {
        var items = list.Items.OrderBy(i => i.Position).ToList();
        var ids = items.Select(i => i.TrackId).OfType<Guid>().Distinct().ToList();
        var tracks = await db.Tracks.AsNoTracking()
            .Where(t => ids.Contains(t.Id) && t.RetiredAt == null && t.MissingSince == null)
            .ToDictionaryAsync(t => t.Id, cancellationToken);
        var artist = await db.Shows.IgnoreQueryFilters().Where(s => s.Id == list.ShowId).Select(s => s.Name)
                .SingleOrDefaultAsync(cancellationToken)
            ?? await db.Stations.Where(s => s.Id == list.StationId).Select(s => s.Name).SingleAsync(cancellationToken);

        var isReachable = true;
        List<PlayoutSound> media = [];
        for (var index = 0; index < items.Count && media.Count < PlayoutRules.MaxMedia; index++)
        {
            var item = items[index];
            if (!item.IsVoice)
            {
                if (SongOf(item) is { } song && !(media is [.., var last] && PlayoutRules.IsSameTitle(last, song)))
                {
                    media.Add(song);
                }

                continue;
            }

            if (media is [.., { AudioVersionId: null } before] && before.PreparedItemId == items[index - 1].Id
                && items.ElementAtOrDefault(index + 1) is { } next && SongOf(next) is { } after
                && media.Count + 1 < PlayoutRules.MaxMedia
                && await VoiceAsync(item) is { } voice
                && !PlayoutRules.IsSameTitle(before, voice) && !PlayoutRules.IsSameTitle(voice, after))
            {
                media.Add(voice);
            }
        }

        return media;

        PlayoutSound? SongOf(PreparedItem item) =>
            item.TrackId is { } id && tracks.GetValueOrDefault(id) is { AiredMs: > 0 } track
                ? new(track.MediaRef, track.Title.Length > 0 ? track.Title : track.Path,
                    track.Artist.Length > 0 ? track.Artist : null, TimeSpan.FromMilliseconds(track.AiredMs))
                { PreparedItemId = item.Id }
                : null;

        async Task<PlayoutSound?> VoiceAsync(PreparedItem item)
        {
            var asset = await db.AudioAssets.AsNoTracking().SingleOrDefaultAsync(
                a => a.Id == item.SoundId && a.Status == AudioStatus.Ready, cancellationToken);
            var version = await db.AudioVersions.SingleOrDefaultAsync(
                v => v.Id == item.SoundVersionId, cancellationToken);
            if (asset is null || asset.ExpiresAt <= list.StartsAt || version?.DurationMs is null
                || (!isReachable && version.AzuracastMediaId is null)
                || await VoiceTrackService.IsHeldBackAsync(db, asset.Id, cancellationToken))
            {
                return null;
            }

            try
            {
                return await sounds.SendAsync(version, asset, artist, cancellationToken) with
                {
                    Mix = item.Mix,
                    PreparedItemId = item.Id,
                };
            }
            catch (Exception exception) when (exception is AzuraCastException or IOException)
            {
                // La voix rejoindra la liste à un prochain passage. Injoignable : inutile d'attendre à chaque voix.
                isReachable &= exception is IOException;
                LogVoice(list.Id, item.Id, (exception as AzuraCastException)?.Code ?? "audio_unavailable");
                return null;
            }
        }
    }

    private static bool IsSame(PlayoutItem item, PlayoutRequest request) =>
        item.Label == request.Label
        && item.Media.OrderBy(m => m.Position)
            .Select(m => (m.MediaRef, m.DurationMs, m.AudioVersionId, m.PreparedItemId, m.Mix))
            .SequenceEqual(request.Media.Select(s =>
                (s.MediaRef, (int)s.Duration.TotalMilliseconds, s.AudioVersionId, s.PreparedItemId, s.Mix)));

    /// <summary>État des émissions en cours. Plugin injoignable : l'état reste, la supervision prévient.</summary>
    private async Task FollowAsync(Guid stationId, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var now = time.GetUtcNow();
        var (from, to) = (now + _notice, now - PlanSettler.Grace);
        var current = await db.PreparedShows
            .Where(s => s.StationId == stationId && s.StartsAt <= from && s.EndsAt > to
                && (s.AirState == null || (s.AirState != PreparedAirState.Live && s.AirState != PreparedAirState.Ended)))
            .Join(db.PlayoutItems.Where(i => i.Status == PlayoutStatus.Synced), s => s.Id, i => i.PreparedShowId,
                (s, i) => new { Show = s, i.Id, i.Label })
            .ToListAsync(cancellationToken);
        if (current.Count == 0)
        {
            return;
        }

        IReadOnlyList<PluginShow> states;
        try
        {
            states = (await plugin.GetHealthAsync(cancellationToken)).Shows ?? [];
        }
        catch (AzuraCastException exception)
        {
            LogState(exception.Code);
            return;
        }

        foreach (var row in current)
        {
            var state = states.FirstOrDefault(s => s.ItemId == row.Id)?.State;
            if (state is not (PreparedAirState.Waiting or PreparedAirState.Open or PreparedAirState.Live
                or PreparedAirState.Unavailable or PreparedAirState.Ended))
            {
                continue;
            }

            row.Show.AirState = state;
            if (state is PreparedAirState.Live or PreparedAirState.Unavailable && row.Show.AlertedAt is null)
            {
                row.Show.AlertedAt = now;
                await NotifyAsync(row.Show, NotificationType.PreparedStopped, row.Label,
                    ServerTexts.Get($"prepared.stop.{state}"), cancellationToken);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Émission jugée : prévient si rien n'est passé, ou s'il manque des voix.</summary>
    private async Task ReportAsync(Guid stationId, CancellationToken cancellationToken)
    {
        var since = time.GetUtcNow().AddDays(-1);
        var settled = await db.PreparedShows
            .Where(s => s.StationId == stationId && s.EndsAt > since && s.AlertedAt == null)
            .Join(db.PlayoutItems.Include(i => i.Media).Where(i => i.SettledAt != null
                    && (i.Status == PlayoutStatus.Missed
                        || (i.Status == PlayoutStatus.Partial && i.Media.Any(m => m.AudioVersionId != null
                            && (m.Status == PlayoutStatus.Missed || m.Status == PlayoutStatus.Partial))))),
                s => s.Id, i => i.PreparedShowId, (s, i) => new { Show = s, Item = i })
            .ToListAsync(cancellationToken);
        foreach (var row in settled)
        {
            var voices = await db.PlayoutItemMedia.AsNoTracking()
                .Where(m => m.ItemId == row.Item.Id && m.AudioVersionId != null
                    && (m.Status == PlayoutStatus.Missed || m.Status == PlayoutStatus.Partial))
                .OrderBy(m => m.Position)
                .Select(m => m.Title)
                .ToListAsync(cancellationToken);
            row.Show.AlertedAt = time.GetUtcNow();
            var reason = row.Item.Status == PlayoutStatus.Missed
                ? ServerTexts.Get("prepared.missed.show")
                : ServerTexts.Get("prepared.missed.voices", new Dictionary<string, string>
                {
                    ["voices"] = string.Join(", ", voices),
                });
            await NotifyAsync(row.Show, NotificationType.PreparedIncomplete, row.Item.Label, reason, cancellationToken);
        }

        if (settled.Count > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    private async Task NotifyAsync(
        PreparedShow list, string type, string label, string reason, CancellationToken cancellationToken)
    {
        var data = new Dictionary<string, string>
        {
            ["label"] = label,
            ["date"] = await db.LocalDateAsync(time, list.StartsAt, cancellationToken),
            ["reason"] = reason,
        };
        var recipients = await db.Users
            .Where(u => u.StationId == list.StationId && u.IsActive
                && (u.Id == list.PreparedById
                    || u.Grants.Any(g => g.Role == Role.Admin || g.Role == Role.StationManager)))
            .ToListAsync(cancellationToken);
        foreach (var user in recipients)
        {
            await notifications.NotifyAsync(user, type, data, cancellationToken);
        }
    }

    /// <summary>Nom de l'émission, sinon celui de l'heure type.</summary>
    private async Task<string> LabelAsync(PreparedShow list, CancellationToken cancellationToken) =>
        await db.Shows.IgnoreQueryFilters().Where(s => s.Id == list.ShowId).Select(s => s.Name)
            .SingleOrDefaultAsync(cancellationToken)
        ?? await db.MusicClocks.IgnoreQueryFilters().Where(c => c.Id == list.ClockId).Select(c => c.Name)
            .SingleAsync(cancellationToken);

    [LoggerMessage(LogLevel.Warning, "Émission préparée {ShowId} non envoyée dans le plan : {Code}.")]
    private partial void LogNotSent(Guid showId, string code);

    [LoggerMessage(LogLevel.Warning, "Émission préparée {ShowId} : voix {ItemId} laissée de côté, {Code}.")]
    private partial void LogVoice(Guid showId, Guid itemId, string code);

    [LoggerMessage(LogLevel.Warning, "État des émissions préparées inconnu : {Code}.")]
    private partial void LogState(string code);
}
