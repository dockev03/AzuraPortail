namespace AzuraPortail.Core.Playout;

public static class StudioAlertChange
{
    public const string Added = "added";
    public const string Replaced = "replaced";
    public const string Withdrawn = "withdrawn";
}

/// <summary>Changement de dernière minute d'un élément du plan, signalé au studio (STU-05).</summary>
public sealed class StudioAlert : StationEntity
{
    /// <summary>Un changement est « de dernière minute » quand l'élément est prévu dans ce délai.</summary>
    public static readonly TimeSpan Lead = TimeSpan.FromHours(1);

    public required Guid PlayoutItemId { get; init; }

    /// <summary>Chronique d'origine, quand l'élément en vient.</summary>
    public Guid? SegmentId { get; set; }

    public required string Change { get; init; }

    public required string Label { get; init; }

    public required DateTimeOffset DueAt { get; init; }

    public required DateTimeOffset WindowEnd { get; init; }

    /// <summary>Révision du plan qui porte ce changement.</summary>
    public required long Revision { get; init; }

    /// <summary>Fichiers retirés : leur passage après coup prouve que le changement est arrivé trop tard.</summary>
    public Guid[] RemovedVersionIds { get; init; } = [];

    /// <summary>Les mêmes, par identifiant AzuraCast, pour les passages du H24.</summary>
    public string[] RemovedMediaRefs { get; init; } = [];

    public DateTimeOffset? SeenAt { get; set; }

    /// <summary>Plan accepté par le plugin.</summary>
    public DateTimeOffset? AppliedH24At { get; set; }

    /// <summary>Révision annoncée par AntennaLive sans son manquant.</summary>
    public DateTimeOffset? AppliedStudioAt { get; set; }

    /// <summary>Le studio garde l'ancienne version, déjà commencée : le changement est arrivé trop tard.</summary>
    public DateTimeOffset? KeptByStudioAt { get; set; }

    public static bool IsLastMinute(DateTimeOffset dueAt, DateTimeOffset windowEnd, DateTimeOffset now) =>
        dueAt <= now + Lead && windowEnd > now;
}
