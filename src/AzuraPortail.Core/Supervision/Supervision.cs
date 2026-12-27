using AzuraPortail.Core.Statistics;

namespace AzuraPortail.Core.Supervision;

/// <summary>Ce qui est surveillé (STU-07). <see cref="Portal"/> ne sert qu'à dater les contrôles.</summary>
public static class Components
{
    public const string Portal = "portal";
    public const string AzuraCast = "azuracast";
    public const string Plugin = "plugin";
    public const string Disk = "disk";
    public const string AntennaLive = "antenna_live";
    public const string Encoder = "encoder";

    /// <summary>Réglages d'AzuraCast dont dépend l'historique d'audience (PIL-06).</summary>
    public const string Audience = "audience";
}

public static class ComponentStatus
{
    public const string Ok = "ok";
    public const string Down = "down";

    /// <summary>Appareil du studio muet : normal hors émission.</summary>
    public const string Offline = "offline";
}

/// <summary>Pourquoi un composant n'est pas en état.</summary>
public static class ComponentReasons
{
    public const string Unreachable = "unreachable";
    public const string StationOffline = "station_offline";
    public const string DiskFull = "disk_full";
    public const string DiskUnreadable = "disk_unreadable";
    public const string Offline = "offline";
    public const string NotStreaming = "not_streaming";
    public const string Silence = "silence";
    public const string AudienceOff = "audience_off";
    public const string AudienceShort = "audience_short";
    public const string PluginOutdated = "plugin_outdated";
}

/// <param name="Value">Pourcentage d'occupation pour le disque.</param>
public sealed record ComponentCheck(string Status, string? Reason = null, int? Value = null)
{
    public static readonly ComponentCheck Ok = new(ComponentStatus.Ok);
}

/// <summary>Dernier état connu d'un composant, et l'alerte en cours.</summary>
public sealed class ComponentState : StationEntity
{
    public required string Component { get; init; }

    public string Status { get; set; } = ComponentStatus.Ok;

    public string? Reason { get; set; }

    public int? Value { get; set; }

    /// <summary>Début de l'état actuel.</summary>
    public DateTimeOffset Since { get; set; }

    public DateTimeOffset CheckedAt { get; set; }

    /// <summary>Début de la panne qui compte, celle qui mènera à une alerte.</summary>
    public DateTimeOffset? FaultSince { get; set; }

    /// <summary>Alerte envoyée, retour à la normale attendu.</summary>
    public DateTimeOffset? AlertedAt { get; set; }
}

/// <summary>Dernier état annoncé par un encodeur (STU-08). Aucun historique.</summary>
public sealed class EncoderState : StationEntity
{
    public required Guid DeviceId { get; init; }

    public bool Streaming { get; set; }

    public bool Silence { get; set; }

    public bool Clipping { get; set; }

    /// <summary>Nul : pas assez de son pour mesurer.</summary>
    public double? Lufs { get; set; }

    public bool Recording { get; set; }

    /// <summary>Cet encodeur est le PC de secours.</summary>
    public bool Standby { get; set; }

    public string Version { get; set; } = "";

    public DateTimeOffset ReceivedAt { get; set; }
}

public enum SupervisionAction
{
    None,
    Alert,
    Recovered,
}

public static class SupervisionRules
{
    public static readonly TimeSpan AlertDelay = TimeSpan.FromMinutes(5);

    /// <summary>Pendant un direct prévu, cinq minutes de panne seraient trop longues.</summary>
    public static readonly TimeSpan LiveAlertDelay = TimeSpan.FromMinutes(2);

    /// <summary>Les appareils appellent toutes les 15 s, leur dernière vue est notée à la minute.</summary>
    public static readonly TimeSpan DeviceSilentAfter = TimeSpan.FromMinutes(2);

    /// <summary>Sans contrôle depuis ce délai, la supervision elle-même était arrêtée.</summary>
    public static readonly TimeSpan StoppedAfter = TimeSpan.FromMinutes(5);

    public static bool IsSilent(DateTimeOffset? seenAt, DateTimeOffset now) =>
        !(now - seenAt < DeviceSilentAfter);

    public static ComponentCheck AntennaLive(IEnumerable<DateTimeOffset?> seenAt, DateTimeOffset now) =>
        seenAt.All(seen => IsSilent(seen, now))
            ? new(ComponentStatus.Offline, ComponentReasons.Offline)
            : ComponentCheck.Ok;

    /// <param name="collects">Nul : le plugin est trop ancien pour le dire.</param>
    /// <param name="keepDays">0 : sans limite.</param>
    public static ComponentCheck Audience(bool? collects, int keepDays) => collects switch
    {
        null => new(ComponentStatus.Down, ComponentReasons.PluginOutdated),
        false => new(ComponentStatus.Down, ComponentReasons.AudienceOff),
        _ when keepDays is not 0 and < ListenerStatRules.MinKeepDays =>
            new(ComponentStatus.Down, ComponentReasons.AudienceShort),
        _ => ComponentCheck.Ok,
    };

    /// <summary>Un seul encodeur qui diffuse du son suffit : le secours couvre le principal.</summary>
    public static ComponentCheck Encoder(IEnumerable<EncoderState> states, DateTimeOffset now)
    {
        var online = states.Where(s => !IsSilent(s.ReceivedAt, now)).ToList();
        if (online.Count == 0)
        {
            return new(ComponentStatus.Offline, ComponentReasons.Offline);
        }

        if (online.Any(s => s is { Streaming: true, Silence: false }))
        {
            return ComponentCheck.Ok;
        }

        return new(
            ComponentStatus.Down,
            online.Any(s => s.Streaming) ? ComponentReasons.Silence : ComponentReasons.NotStreaming);
    }

    /// <summary>
    /// Met à jour l'état et dit quoi envoyer. Une alerte par panne, puis un retour à la normale.
    /// </summary>
    /// <param name="expected">Faux : la panne est sans conséquence, un studio éteint hors émission.</param>
    /// <param name="suppressed">Une autre panne l'explique : ni alerte, ni remise à zéro.</param>
    public static SupervisionAction Judge(
        ComponentState state,
        ComponentCheck check,
        bool expected,
        bool suppressed,
        DateTimeOffset now,
        TimeSpan delay)
    {
        if (state.Status != check.Status)
        {
            state.Since = now;
        }

        state.Status = check.Status;
        state.Reason = check.Reason;
        state.Value = check.Value;
        state.CheckedAt = now;

        if (check.Status == ComponentStatus.Ok)
        {
            var alerted = state.AlertedAt is not null;
            state.FaultSince = state.AlertedAt = null;
            return alerted ? SupervisionAction.Recovered : SupervisionAction.None;
        }

        if (!expected)
        {
            state.FaultSince = state.AlertedAt = null;
            return SupervisionAction.None;
        }

        if (suppressed)
        {
            return SupervisionAction.None;
        }

        state.FaultSince ??= now;
        if (state.AlertedAt is not null || now - state.FaultSince < delay)
        {
            return SupervisionAction.None;
        }

        state.AlertedAt = now;
        return SupervisionAction.Alert;
    }
}
