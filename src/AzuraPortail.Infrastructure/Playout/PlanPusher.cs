using AzuraPortail.Core.Access;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Plays;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Notifications;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AzuraPortail.Infrastructure.Playout;

/// <summary>
/// Envoie au plugin le plan des 48 prochaines heures : dès un changement, sinon toutes les 5 minutes.
/// Un échec ne perd rien : le changement reste à envoyer, le passage suivant recommence.
/// </summary>
public sealed partial class PlanPusher(
    PortalDbContext db,
    IAzuraCastPluginClient plugin,
    NotificationService notifications,
    TimeProvider timeProvider,
    ILogger<PlanPusher> logger) : IJobHandler
{
    public const string Type = "plan.push";

    /// <summary>Rythme de contrôle. Sans changement, l'envoi suit <see cref="Refresh"/>.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    public static readonly TimeSpan Refresh = TimeSpan.FromMinutes(5);

    private const int MaxTries = 4;
    private const string VoiceTrackCapability = "voice_track";
    private const string VoiceChainCapability = "voice_chain";
    private const string VoiceTrackUnavailable = "voice_track_unavailable";
    private const string ShowCapability = "show";
    private const string RecordedShowCapability = "recorded_show";
    internal const string ShowUnavailable = "show_unavailable";

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        if (await db.FirstStationIdAsync(cancellationToken) is not { } stationId)
        {
            return;
        }

        await using var scope = await PlayoutLock.TakeAsync(db, stationId, cancellationToken);
        var state = scope.State;
        var now = timeProvider.GetUtcNow();
        if (!state.HasChanges && state.SentAt is { } sentAt && now - sentAt < Refresh)
        {
            return;
        }

        try
        {
            await SendAsync(state, now, cancellationToken);
            state.HasChanges = false;
            state.SentAt = now;
            await ConfirmAlertsAsync(state, now, cancellationToken);
        }
        catch (AzuraCastException exception)
        {
            LogNotSent(exception.Code);
        }

        // Même en échec : la révision a pu être reçue, elle ne resservira pas avec un autre contenu.
        await scope.CommitAsync(cancellationToken);
    }

    private async Task SendAsync(PlayoutState state, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var to = now + PlayoutPlan.Horizon;
        var open = await db.PlayoutItems.Include(i => i.Media)
            .Where(i => i.StationId == state.StationId && i.WindowEnd >= now && i.DueAt < to)
            .OrderBy(i => i.DueAt).ThenBy(i => i.Id)
            .ToListAsync(cancellationToken);

        // La fenêtre du plan couvre aussi les éléments annulés ou pris par le studio : absents, ils sont retirés.
        var from = open.Select(i => i.DueAt).Append(now).Min();
        // Un passage du studio peut être arrivé sans être encore jugé.
        var ids = open.Select(i => (Guid?)i.Id).ToList();
        var inStudio = await db.Plays
            .Where(p => ids.Contains(p.PlanItemId) && p.Origin == PlayOrigin.Studio)
            .Select(p => p.PlanItemId!.Value)
            .ToHashSetAsync(cancellationToken);
        List<PlayoutItem> items = [.. open.Where(i => i.StudioStartedAt is null && i.StudioHeldAt is null
            && !inStudio.Contains(i.Id) && i.Status is (PlayoutStatus.Planned or PlayoutStatus.Synced))];
        HashSet<string> unknown = new(StringComparer.Ordinal);
        // Un plugin trop ancien refuserait le plan entier : l'élément qu'il ne connaît pas n'est pas envoyé.
        IReadOnlyList<string> capabilities = items.Any(i => CapabilityOf(i) is not null)
            ? (await plugin.GetHealthAsync(cancellationToken)).Capabilities : [];
        HashSet<Guid> unsupported = [.. items
            .Where(i => CapabilityOf(i) is { } needed && !capabilities.Contains(needed)).Select(i => i.Id)];
        var mixes = await db.VoiceMixesAsync(items, cancellationToken);
        var recorded = items.Where(i => i.IsRecorded && !unsupported.Contains(i.Id)).ToList();

        for (var tries = 1; ; tries++)
        {
            List<PlayoutItem> sent = [.. items.Where(i => !unsupported.Contains(i.Id)
                && !i.Media.Any(m => unknown.Contains(m.MediaRef)))];
            state.Revision++;
            try
            {
                await plugin.PutPlanAsync(
                    new BroadcastPlan(1, state.Revision, from, to, [.. sent.Select(i => ToContract(i, mixes, recorded))]), cancellationToken);
                await RecordAsync(state, items, sent, unsupported, cancellationToken);
                return;
            }
            catch (AzuraCastException exception) when (tries < MaxTries)
            {
                switch (exception.Code)
                {
                    // Base du portail restaurée : on repart au-dessus de la révision du plugin.
                    case AzuraCastErrors.StaleRevision:
                        var health = await plugin.GetHealthAsync(cancellationToken);
                        state.Revision = Math.Max(state.Revision, health.PlanRevision);
                        break;

                    // Le plugin refuse le plan entier : on écarte les éléments fautifs, le reste part.
                    case AzuraCastErrors.UnknownMedia when exception.Media.Any(unknown.Add):
                        unknown.UnionWith(exception.Media);
                        break;

                    default:
                        throw;
                }
            }
        }
    }

    /// <summary>
    /// Plan accepté : les changements de dernière minute sont appliqués au H24 (STU-05), sauf pour un élément
    /// qu'AzuraCast a refusé.
    /// </summary>
    private async Task ConfirmAlertsAsync(PlayoutState state, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await db.SaveChangesAsync(cancellationToken);
        await db.StudioAlerts
            .Where(a => a.StationId == state.StationId && a.AppliedH24At == null && a.Revision <= state.Revision
                && !db.PlayoutItems.Any(i => i.Id == a.PlayoutItemId && i.Issue != null))
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.AppliedH24At, now), cancellationToken);
    }

    private async Task RecordAsync(
        PlayoutState state,
        List<PlayoutItem> items,
        List<PlayoutItem> sent,
        HashSet<Guid> unsupported,
        CancellationToken cancellationToken)
    {
        foreach (var item in sent)
        {
            item.Status = PlayoutStatus.Synced;
            item.Revision ??= state.Revision;
            item.Issue = null;
        }

        foreach (var item in items.Except(sent))
        {
            var before = item.Issue;
            item.Status = PlayoutStatus.Planned;
            item.Issue = !unsupported.Contains(item.Id) ? AzuraCastErrors.UnknownMedia
                : item.Source == PlayoutSource.Show ? ShowUnavailable : VoiceTrackUnavailable;
            // Un titre d'horloge est remplacé par la génération : rien à faire à la main.
            if (item.Issue == AzuraCastErrors.UnknownMedia && before != item.Issue && item.Source != PlayoutSource.Clock)
            {
                await NotifyAsync(item, cancellationToken);
            }
        }
    }

    private async Task NotifyAsync(PlayoutItem item, CancellationToken cancellationToken)
    {
        var data = new Dictionary<string, string>
        {
            ["label"] = item.Label,
            ["date"] = await db.LocalDateAsync(timeProvider, item.DueAt, cancellationToken),
        };
        var recipients = await db.Users
            .Where(u => u.StationId == item.StationId && u.IsActive
                && (u.Grants.Any(g => g.Role == Role.Admin || g.Role == Role.StationManager)
                    || db.VoiceTracks.Any(v => v.Id == item.VoiceTrackId
                        && db.AudioAssets.Any(a => a.Id == v.AudioAssetId && a.OwnerId == u.Id))))
            .ToListAsync(cancellationToken);
        foreach (var user in recipients)
        {
            await notifications.NotifyAsync(user, NotificationType.PlayoutUnknownMedia, data, cancellationToken);
        }
    }

    /// <summary>Capacité que le plugin doit annoncer pour cet élément. Nulle : toutes les versions le connaissent.</summary>
    private static string? CapabilityOf(PlayoutItem item) => item.Source switch
    {
        PlayoutSource.VoiceTrack => item.Media.Count > 1 ? VoiceChainCapability : VoiceTrackCapability,
        PlayoutSource.Show => item.IsRecorded ? RecordedShowCapability : ShowCapability,
        _ => null,
    };

    /// <summary>
    /// Écran strict prévu pendant une émission enregistrée : envoyé en souple, il attend une coupure au lieu de couper
    /// une partie (QO-17, ADR-84). Une chronique ou une urgence stricte coupe toujours.
    /// </summary>
    private static bool Waits(PlayoutItem item, List<PlayoutItem> recorded) =>
        item.Source == PlayoutSource.AdBreak
        && recorded.Exists(r => item.DueAt >= r.DueAt && item.DueAt < r.Airing!.EndsAt);

    private static PlanItem ToContract(
        PlayoutItem item, IReadOnlyDictionary<Guid, VoiceMix> mixes, List<PlayoutItem> recorded) => new(
        item.Id,
        item.Source switch
        {
            PlayoutSource.AdBreak => PlanItemKind.AdBreak,
            PlayoutSource.Segment => PlanItemKind.Segment,
            PlayoutSource.Fallback => PlanItemKind.Fallback,
            PlayoutSource.VoiceTrack => PlanItemKind.VoiceTrack,
            PlayoutSource.Show => PlanItemKind.Show,
            _ => PlanItemKind.Clock,
        },
        item.DueAt,
        item.WindowEnd,
        item.Mode == PlayoutMode.Strict && !Waits(item, recorded) ? PlanItemMode.Strict : PlanItemMode.Soft,
        item.Priority,
        [.. item.Media.OrderBy(m => m.Position).Select(m => m.MediaRef)],
        item.VoiceTrackId is { } voice ? mixes.GetValueOrDefault(voice) : null,
        item.Source != PlayoutSource.Show || item.IsRecorded ? null
            : [.. item.Media.Where(m => m.AudioVersionId is not null).OrderBy(m => m.Position)
                .Select(m => new PlanVoice(m.Position, m.Mix))],
        item.Airing is not { } airing ? null
            : [.. airing.Breaks.Select(b => new PlanBreak(b.After, b.ItemId, b.NotBefore))]);

    [LoggerMessage(LogLevel.Warning, "Plan non envoyé au plugin : {Code}. Nouvel essai au passage suivant.")]
    private partial void LogNotSent(string code);
}
