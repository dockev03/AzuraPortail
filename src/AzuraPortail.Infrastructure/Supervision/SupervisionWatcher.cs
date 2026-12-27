using System.Globalization;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Devices;
using AzuraPortail.Core.OnAir;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Core.Supervision;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Archive;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Notifications;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Schedules;
using AzuraPortail.Infrastructure.Texts;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Supervision;

/// <summary>
/// Supervision (STU-07) : AzuraCast, plugin, disque, AntennaLive et encodeur. Ne fait qu'observer et
/// prévenir, rien ici ne touche à l'antenne. La base et le portail arrêtés ne peuvent pas s'annoncer
/// eux-mêmes : la reprise est signalée après coup, et <c>/health/worker</c> se surveille de l'extérieur.
/// </summary>
public sealed class SupervisionWatcher(
    PortalDbContext db,
    IAzuraCastClient azuraCast,
    IAzuraCastPluginClient plugin,
    AudioStorage audio,
    ArchiveStorage archive,
    ScheduleService schedules,
    NotificationService notifications,
    TimeProvider timeProvider) : IJobHandler
{
    public const string Type = "supervision.watch";

    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        if (await db.Stations.AsNoTracking().OrderBy(s => s.CreatedAt).FirstOrDefaultAsync(cancellationToken)
            is not { } station || StationClock.TryCreate(station.TimeZone, timeProvider) is not { } clock)
        {
            return;
        }

        // Lectures distantes avant la transaction : une source muette ne doit pas la tenir ouverte.
        var azuraCastCheck = await ReadAzuraCastAsync(cancellationToken);
        var (pluginCheck, audienceCheck) = await ReadPluginAsync(cancellationToken);
        var disk = ReadDisk();

        var now = timeProvider.GetUtcNow();
        var published = await schedules.PublishedAsync(cancellationToken);
        var live = published is not null
            && OnAirRules.ProgrammeAt(published.ToContent(), clock, now)?.Planned.Kind == ScheduleKind.Live;
        var delay = live ? SupervisionRules.LiveAlertDelay : SupervisionRules.AlertDelay;

        var checks = new Dictionary<string, ComponentCheck>
        {
            [Components.Disk] = disk,
        };
        if (azuraCastCheck is not null)
        {
            checks[Components.AzuraCast] = azuraCastCheck;
        }

        if (pluginCheck is not null)
        {
            checks[Components.Plugin] = pluginCheck;
        }

        if (audienceCheck is not null)
        {
            checks[Components.Audience] = audienceCheck;
        }

        var devices = await db.Devices.AsNoTracking()
            .Where(d => d.StationId == station.Id && d.PairedAt != null && d.RevokedAt == null)
            .Select(d => new { d.Id, d.Kind, d.LastSeenAt })
            .ToListAsync(cancellationToken);
        var antennaLive = devices.Where(d => d.Kind == DeviceKind.AntennaLive).ToList();
        if (antennaLive.Count > 0)
        {
            checks[Components.AntennaLive] =
                SupervisionRules.AntennaLive(antennaLive.Select(d => d.LastSeenAt), now);
        }

        var encoders = devices.Where(d => d.Kind == DeviceKind.Encoder).Select(d => d.Id).ToList();
        if (encoders.Count > 0)
        {
            var states = await db.EncoderStates.AsNoTracking()
                .Where(s => encoders.Contains(s.DeviceId))
                .ToListAsync(cancellationToken);
            checks[Components.Encoder] = SupervisionRules.Encoder(states, now);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var rows = await db.ComponentStates.Where(s => s.StationId == station.Id)
            .ToDictionaryAsync(s => s.Component, cancellationToken);
        var messages = new List<(string Type, Dictionary<string, string> Data)>();

        ComponentState Row(string component)
        {
            if (!rows.TryGetValue(component, out var row))
            {
                row = new ComponentState { StationId = station.Id, Component = component, Since = now };
                rows[component] = row;
                db.ComponentStates.Add(row);
            }

            return row;
        }

        var portal = Row(Components.Portal);
        if (portal.CheckedAt != default && now - portal.CheckedAt >= SupervisionRules.StoppedAfter)
        {
            messages.Add((NotificationType.SupervisionStopped, new()
            {
                ["from"] = Local(clock, portal.CheckedAt),
                ["to"] = Local(clock, now),
            }));
            // Rien n'a été observé entre-temps : les pannes non signalées repartent de zéro.
            foreach (var row in rows.Values.Where(r => r.AlertedAt is null))
            {
                row.FaultSince = null;
            }
        }

        portal.CheckedAt = now;

        // Ce qui n'est plus configuré n'est plus montré. Plugin muet : ses réglages restent ceux qu'on connaît.
        db.ComponentStates.RemoveRange(
            rows.Values.Where(r => r.Component != Components.Portal && !checks.ContainsKey(r.Component)
                && (r.Component != Components.Audience || pluginCheck is null)));

        var azuraCastDown = azuraCastCheck is { Status: not ComponentStatus.Ok };
        foreach (var (component, check) in checks)
        {
            var row = Row(component);
            var faultSince = row.FaultSince;
            var expected = component is not (Components.AntennaLive or Components.Encoder) || live;
            var action = SupervisionRules.Judge(
                row, check, expected, component == Components.Plugin && azuraCastDown, now, delay);
            if (action == SupervisionAction.None)
            {
                continue;
            }

            var data = new Dictionary<string, string>
            {
                ["component"] = ServerTexts.Get($"supervision.component.{component}"),
                ["since"] = Local(clock, row.FaultSince ?? faultSince ?? now),
                ["at"] = Local(clock, now),
            };
            if (action == SupervisionAction.Recovered)
            {
                messages.Add((NotificationType.ComponentRecovered, data));
                continue;
            }

            data["reason"] = ServerTexts.Get($"supervision.reason.{check.Reason}");
            if (check.Value is { } percent)
            {
                data["percent"] = percent.ToString(CultureInfo.InvariantCulture);
            }

            messages.Add((
                check.Reason == ComponentReasons.DiskFull
                    ? NotificationType.DiskAlmostFull
                    : NotificationType.ComponentDown,
                data));
        }

        await db.SaveChangesAsync(cancellationToken);
        if (messages.Count > 0)
        {
            var users = await db.Users
                .Where(u => u.IsActive && u.Grants.Any(g =>
                    (g.Role == Role.Admin || g.Role == Role.StationManager) && g.ShowId == null))
                .ToListAsync(cancellationToken);
            foreach (var (type, data) in messages)
            {
                foreach (var user in users)
                {
                    await notifications.NotifyAsync(user, type, data, cancellationToken);
                }
            }
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private static string Local(StationClock clock, DateTimeOffset instant) =>
        clock.ToLocal(instant).ToString("dd/MM 'à' HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Nul : AzuraCast n'est pas configuré, il n'y a rien à surveiller.</summary>
    private async Task<ComponentCheck?> ReadAzuraCastAsync(CancellationToken cancellationToken)
    {
        try
        {
            return (await azuraCast.GetNowPlayingAsync(cancellationToken)).IsOnline
                ? ComponentCheck.Ok
                : new(ComponentStatus.Down, ComponentReasons.StationOffline);
        }
        catch (AzuraCastException exception)
        {
            return Failed(exception);
        }
    }

    private async Task<(ComponentCheck? Plugin, ComponentCheck? Audience)> ReadPluginAsync(CancellationToken cancellationToken)
    {
        try
        {
            var audience = (await plugin.GetHealthAsync(cancellationToken)).Audience;
            return (ComponentCheck.Ok, SupervisionRules.Audience(
                audience is null ? null : audience.Level == PluginAudienceSettings.All, audience?.KeepDays ?? 0));
        }
        catch (AzuraCastException exception)
        {
            return (Failed(exception), null);
        }
    }

    private static ComponentCheck? Failed(AzuraCastException exception) =>
        exception.Code == AzuraCastErrors.NotConfigured
            ? null
            : new(ComponentStatus.Down, ComponentReasons.Unreachable);

    /// <summary>Le plus rempli des deux volumes, sons et archive.</summary>
    private ComponentCheck ReadDisk()
    {
        try
        {
            var used = new[] { audio.Space(), archive.Space() }.Max(s => 1 - ((double)s.Free / s.Total));
            var percent = (int)(used * 100);
            return used < AudioRules.DiskAlertRatio
                ? new(ComponentStatus.Ok, Value: percent)
                : new(ComponentStatus.Down, ComponentReasons.DiskFull, percent);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new(ComponentStatus.Down, ComponentReasons.DiskUnreadable);
        }
    }
}
