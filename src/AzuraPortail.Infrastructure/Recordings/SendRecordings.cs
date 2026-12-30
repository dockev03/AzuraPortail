using System.Globalization;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Music;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Recordings;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Notifications;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using AzuraPortail.Infrastructure.Texts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AzuraPortail.Infrastructure.Recordings;

/// <summary>
/// Met les émissions enregistrées à l'antenne (PAD-04) : chacune, dans les 48 h, est un élément du plan avec ses
/// parties prêtes, dans l'ordre, et les écrans de ses coupures. Suit ensuite l'état donné par AzuraCast et prévient
/// de ce qui ne passera pas, ou n'est pas passé. Rien n'est prêt, ou rien ne part : l'AutoDJ garde le créneau.
/// </summary>
public sealed partial class SendRecordings(
    PortalDbContext db, RecordingService recordings, RecordingScreens screens, PlayoutSounds sounds, PlayoutPlan plan,
    IAzuraCastPluginClient plugin, NotificationService notifications, TimeProvider time,
    ILogger<SendRecordings> logger) : IJobHandler
{
    public const string Type = "recording.send";
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    /// <summary>Le plugin prend une émission en charge trois minutes avant son heure.</summary>
    private static readonly TimeSpan _notice = TimeSpan.FromMinutes(3);

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        var station = await db.Stations.AsNoTracking().OrderBy(s => s.CreatedAt).FirstOrDefaultAsync(cancellationToken);
        if (station is null || StationClock.TryCreate(station.TimeZone, time) is not { } clock)
        {
            return;
        }

        await SendAsync(station.Id, clock, cancellationToken);
        await FollowAsync(station.Id, cancellationToken);
        await ReportAsync(station.Id, cancellationToken);
    }

    private async Task SendAsync(Guid stationId, StationClock clock, CancellationToken cancellationToken)
    {
        var first = clock.Today.AddDays(-1);
        if (!await db.Recordings.AnyAsync(r => r.StationId == stationId && r.Date >= first, cancellationToken))
        {
            return;
        }

        var slots = await recordings.SlotsAsync(cancellationToken);
        var deposited = await db.Recordings.AsNoTracking().Where(r => r.StationId == stationId && r.Date >= first)
            .ToListAsync(cancellationToken);
        var now = clock.UtcNow;
        foreach (var recording in deposited)
        {
            var slot = slots.FirstOrDefault(s => RecordingService.Matches(recording, s));
            var start = (slot?.Start ?? recording.StartsAt).ToUniversalTime();
            if (start <= now || start >= now + PlayoutPlan.Horizon)
            {
                continue;
            }

            db.ChangeTracker.Clear();
            try
            {
                await SendAsync(stationId, recording.Id, slot, start, clock, cancellationToken);
            }
            catch (PlayoutException exception)
            {
                // Déjà pris par AzuraCast, ou plugin injoignable : nouvel essai au passage suivant.
                LogNotSent(recording.Id, exception.Code);
            }
            catch (AzuraCastException exception)
            {
                LogNotSent(recording.Id, exception.Code);
            }
        }
    }

    private async Task SendAsync(
        Guid stationId, Guid id, RecordedSlot? slot, DateTimeOffset start, StationClock clock,
        CancellationToken cancellationToken)
    {
        // Hors du verrou : une partie de trois heures met du temps à partir.
        var parts = slot is null ? [] : await PartsAsync(id, cancellationToken);

        await using var scope = await PlayoutLock.TakeAsync(db, stationId, cancellationToken);

        // Même verrou que les écritures de l'émission : un changement fait pendant l'envoi est repris juste après.
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM recording WHERE id = {id} FOR UPDATE", cancellationToken);
        var recording = await db.Recordings.Include(r => r.Parts).SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        var now = time.GetUtcNow();
        if (recording is null || start <= now || !await IsCurrentAsync(recording, parts, slot, cancellationToken))
        {
            return;
        }

        var item = await db.PlayoutItems.AsNoTracking().Include(i => i.Media).SingleOrDefaultAsync(
            i => i.RecordingId == id && i.Status != PlayoutStatus.Cancelled, cancellationToken);
        var isFrozen = RecordingRules.IsFrozen(start, now);
        AiringPlan? airing = null;
        IReadOnlyList<PlayoutItem> due = [];
        if (parts.Count > 0)
        {
            var end = slot!.End.ToUniversalTime();
            (airing, due) = await screens.PlanAsync(
                stationId, [.. parts.Select(p => new AiringPart(p.Sound.Duration, p.Part.AdBreakAfter))],
                start, end, clock, cancellationToken);
            var request = new PlayoutRequest(
                PlayoutSource.Show, recording.Title, start, end, PlayoutMode.Soft, [.. parts.Select(p => p.Sound)],
                RecordingId: id, Airing: airing);
            if (item is null)
            {
                await plan.PublishAsync(stationId, request, cancellationToken);
            }
            else if (PreparedShow.CanEdit(item.DueAt < start ? item.DueAt : start, now) && !IsSame(item, request))
            {
                await plan.ReplaceAsync(stationId, item.Id, request, cancellationToken);
            }
        }
        else if (item is not null)
        {
            await plan.CancelAsync(stationId, item.Id, cancellationToken);
        }

        var hold = slot is null ? RecordingHold.Slot
            : parts.Count == 0 && isFrozen ? RecordingHold.Empty
            : item?.Issue is not null ? RecordingHold.Plugin
            : null;
        if (recording.Hold != hold)
        {
            recording.Hold = hold;
            // Rien n'a été déposé : l'alerte « pas prête » suffit.
            if (hold is not null && recording.Parts.Count > 0)
            {
                await NotifyAsync(recording, start, NotificationType.RecordingHeld,
                    ServerTexts.Get($"recording.hold.{hold}"), cancellationToken);
            }
        }

        if (isFrozen && recording.WarnedAt is null && airing is not null)
        {
            recording.WarnedAt = now;
            if (Warnings(recording, parts, airing, due, clock) is { Count: > 0 } warnings)
            {
                await NotifyAsync(recording, start, NotificationType.RecordingWarning,
                    string.Join(" ", warnings), cancellationToken);
            }
        }

        await scope.CommitAsync(cancellationToken);
    }

    /// <summary>Parties prêtes, dans l'ordre, envoyées à AzuraCast si besoin. Un fichier illisible est sauté.</summary>
    private async Task<List<(RecordingPart Part, PlayoutSound Sound)>> PartsAsync(
        Guid id, CancellationToken cancellationToken)
    {
        var recording = await db.Recordings.AsNoTracking().Include(r => r.Parts)
            .SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (recording is null)
        {
            return [];
        }

        var show = await db.Shows.IgnoreQueryFilters().Where(s => s.Id == recording.ShowId).Select(s => s.Name)
            .SingleAsync(cancellationToken);
        var ready = new List<(RecordingPart, PlayoutSound)>();
        foreach (var part in recording.Parts.OrderBy(p => p.Position))
        {
            var asset = await db.AudioAssets.AsNoTracking().SingleOrDefaultAsync(
                a => a.Id == part.AudioAssetId && a.Status == AudioStatus.Ready, cancellationToken);
            var version = asset is null ? null : await db.AudioVersions.SingleOrDefaultAsync(
                v => v.Id == asset.CurrentVersionId && v.DurationMs != null, cancellationToken);
            if (version is null)
            {
                continue;
            }

            try
            {
                ready.Add((part, await sounds.SendAsync(version, asset!, show, cancellationToken, recording.Title) with
                {
                    RecordingPartId = part.Id,
                }));
            }
            catch (IOException exception)
            {
                LogNoFile(exception, id, part.Position + 1);
            }
        }

        return ready;
    }

    /// <summary>L'émission est restée la même pendant l'envoi de ses fichiers.</summary>
    private async Task<bool> IsCurrentAsync(
        Recording recording, List<(RecordingPart Part, PlayoutSound Sound)> parts, RecordedSlot? slot,
        CancellationToken cancellationToken)
    {
        if (slot is null)
        {
            return true;
        }

        var current = await db.AudioAssets.AsNoTracking()
            .Where(a => a.Status == AudioStatus.Ready && a.CurrentVersionId != null)
            .Join(db.RecordingParts.Where(p => p.RecordingId == recording.Id), a => a.Id, p => p.AudioAssetId,
                (a, p) => new { p.Id, p.AdBreakAfter, p.Position, Version = a.CurrentVersionId!.Value })
            .ToListAsync(cancellationToken);
        return parts.TrueForAll(sent => current.Exists(p => p.Id == sent.Part.Id && p.Position == sent.Part.Position
            && p.AdBreakAfter == sent.Part.AdBreakAfter && p.Version == sent.Sound.AudioVersionId));
    }

    private static bool IsSame(PlayoutItem item, PlayoutRequest request) =>
        item.Label == request.Label && item.DueAt == request.DueAt && item.WindowEnd == request.WindowEnd
        && AiringPlan.IsSame(item.Airing, request.Airing)
        && item.Media.OrderBy(m => m.Position).Select(m => (m.MediaRef, m.RecordingPartId))
            .SequenceEqual(request.Media.Select(s => (s.MediaRef, s.RecordingPartId)));

    /// <summary>Ce qui risque de ne pas passer, dit une fois, quand plus rien ne peut changer.</summary>
    private static List<string> Warnings(
        Recording recording, List<(RecordingPart Part, PlayoutSound Sound)> parts, AiringPlan airing,
        IReadOnlyList<PlayoutItem> due, StationClock clock)
    {
        var missing = recording.Parts.Where(p => !parts.Exists(sent => sent.Part.Id == p.Id)).Select(p => p.Position);
        var cut = parts.Where((_, index) => airing.PartsAt[index] is null).Select(p => p.Part.Position);
        var unplaced = due.Where(i => airing.Unplaced.Contains(i.Id)).Select(i => string.Create(
            CultureInfo.InvariantCulture, $"{i.Label} ({clock.ToLocal(i.DueAt):HH:mm})"));
        return
        [
            .. Say("missing", missing.Order().Select(Number)),
            .. Say("cut", cut.Order().Select(Number)),
            .. Say("unplaced", unplaced),
        ];

        static string Number(int position) => (position + 1).ToString(CultureInfo.InvariantCulture);

        static IEnumerable<string> Say(string what, IEnumerable<string> names) =>
            string.Join(", ", names) is { Length: > 0 } list
                ? [ServerTexts.Get($"recording.warning.{what}", new Dictionary<string, string> { ["names"] = list })]
                : [];
    }

    /// <summary>État des émissions en cours. Plugin injoignable : l'état reste, la supervision prévient.</summary>
    private async Task FollowAsync(Guid stationId, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var now = time.GetUtcNow();
        var (from, to) = (now + _notice, now - PlanSettler.Grace);
        var current = await db.PlayoutItems
            .Where(i => i.StationId == stationId && i.Status == PlayoutStatus.Synced && i.DueAt <= from && i.WindowEnd > to)
            .Join(db.Recordings.Where(r => r.AirState == null
                    || (r.AirState != PreparedAirState.Live && r.AirState != PreparedAirState.Ended)),
                i => i.RecordingId, r => r.Id, (i, r) => new { Recording = r, i.Id, i.DueAt })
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

            row.Recording.AirState = state;
            if (state is PreparedAirState.Live or PreparedAirState.Unavailable && row.Recording.AlertedAt is null)
            {
                row.Recording.AlertedAt = now;
                await NotifyAsync(row.Recording, row.DueAt, NotificationType.RecordingStopped,
                    ServerTexts.Get($"recording.stop.{state}"), cancellationToken);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Émission jugée : prévient si une partie n'est pas passée en entier.</summary>
    private async Task ReportAsync(Guid stationId, CancellationToken cancellationToken)
    {
        var since = time.GetUtcNow().AddDays(-1);
        var settled = await db.PlayoutItems
            .Where(i => i.StationId == stationId && i.SettledAt > since
                && (i.Status == PlayoutStatus.Missed || i.Status == PlayoutStatus.Partial))
            .Join(db.Recordings.Where(r => r.AlertedAt == null), i => i.RecordingId, r => r.Id,
                (i, r) => new { Recording = r, Item = i })
            .ToListAsync(cancellationToken);
        foreach (var row in settled)
        {
            row.Recording.AlertedAt = time.GetUtcNow();
            var parts = await db.RecordingParts.AsNoTracking().Where(p => p.RecordingId == row.Recording.Id)
                .ToDictionaryAsync(p => p.Id, p => p.Position + 1, cancellationToken);
            var media = await db.PlayoutItemMedia.AsNoTracking().Where(m => m.ItemId == row.Item.Id)
                .OrderBy(m => m.Position).ToListAsync(cancellationToken);
            var names = media.Where(m => m.Status != PlayoutStatus.Aired)
                .Select(m => parts.GetValueOrDefault(m.RecordingPartId ?? Guid.Empty, m.Position + 1))
                .Select(n => n.ToString(CultureInfo.InvariantCulture));
            await NotifyAsync(row.Recording, row.Item.DueAt, NotificationType.RecordingIncomplete,
                row.Item.Status == PlayoutStatus.Missed
                    ? ServerTexts.Get("recording.missed.show")
                    : ServerTexts.Get("recording.missed.parts", new Dictionary<string, string>
                    {
                        ["names"] = string.Join(", ", names),
                    }),
                cancellationToken);
        }

        if (settled.Count > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    /// <summary>L'équipe de l'émission, et les responsables d'antenne.</summary>
    private async Task NotifyAsync(
        Recording recording, DateTimeOffset start, string type, string reason, CancellationToken cancellationToken)
    {
        var data = new Dictionary<string, string>
        {
            ["label"] = recording.Title,
            ["date"] = await db.LocalDateAsync(time, start, cancellationToken),
            ["reason"] = reason,
        };
        await NotifyAsync(db, notifications, recording, type, data, cancellationToken);
    }

    internal static async Task NotifyAsync(
        PortalDbContext db, NotificationService notifications, Recording recording, string type,
        Dictionary<string, string> data, CancellationToken cancellationToken)
    {
        var recipients = await db.Users
            .Where(u => u.StationId == recording.StationId && u.IsActive && u.Grants.Any(g =>
                ((g.Role == Role.Host || g.Role == Role.Contributor) && g.ShowId == recording.ShowId)
                || ((g.Role == Role.Admin || g.Role == Role.StationManager)
                    && (g.ShowId == null || g.ShowId == recording.ShowId))))
            .ToListAsync(cancellationToken);
        foreach (var user in recipients)
        {
            await notifications.NotifyAsync(user, type, data, cancellationToken);
        }
    }

    [LoggerMessage(LogLevel.Warning, "Émission enregistrée {Id} non envoyée : {Code}.")]
    private partial void LogNotSent(Guid id, string code);

    [LoggerMessage(LogLevel.Error, "Émission enregistrée {Id} : partie {Number} illisible, laissée de côté.")]
    private partial void LogNoFile(Exception exception, Guid id, int number);

    [LoggerMessage(LogLevel.Warning, "État des émissions enregistrées inconnu : {Code}.")]
    private partial void LogState(string code);
}
