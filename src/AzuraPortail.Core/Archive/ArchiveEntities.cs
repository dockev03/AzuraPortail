namespace AzuraPortail.Core.Archive;

/// <summary>
/// Un fichier de l'archive (PIL-04) : une heure environ, d'un seul tenant. Une reprise en ouvre un autre. Son nom
/// se déduit de <see cref="StartedAt"/>.
/// </summary>
public sealed class ArchiveHour : StationEntity
{
    public required DateTimeOffset StartedAt { get; init; }

    /// <summary>Durée réelle, comptée sur les trames du fichier.</summary>
    public required long DurationMs { get; set; }

    /// <summary>Empreinte du fichier. Nulle tant qu'il s'écrit.</summary>
    public string? Sha256 { get; set; }

    public DateTimeOffset EndedAt => StartedAt.AddMilliseconds(DurationMs);
}

public static class ArchiveGapCause
{
    /// <summary>Flux injoignable, coupé ou muet.</summary>
    public const string Stream = "stream";

    /// <summary>Icecast diffuse son fichier de repli : le son est gardé, mais ce n'est pas l'antenne.</summary>
    public const string Fallback = "fallback";

    /// <summary>Enregistreur arrêté : mise à jour ou panne du portail.</summary>
    public const string Stopped = "stopped";

    /// <summary>Plus assez de place, ou écriture impossible.</summary>
    public const string Disk = "disk";

    /// <summary>Le flux n'est pas du MP3.</summary>
    public const string Format = "format";
}

/// <summary>Période sans antenne dans l'archive. Fin nulle : toujours en cours.</summary>
public sealed class ArchiveGap : StationEntity
{
    public required DateTimeOffset StartedAt { get; init; }

    public DateTimeOffset? EndedAt { get; set; }

    public required string Cause { get; set; }

    /// <summary>Les responsables ont été prévenus.</summary>
    public DateTimeOffset? AlertedAt { get; set; }
}
