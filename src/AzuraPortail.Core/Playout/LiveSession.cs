namespace AzuraPortail.Core.Playout;

public static class LiveSource
{
    public const string Studio = "studio";
    public const string AzuraCast = "azuracast";
}

/// <summary>Prise d'antenne, puis rendu. Une seule ouverte par station.</summary>
public sealed class LiveSession : StationEntity
{
    public required DateTimeOffset StartedAt { get; init; }

    public DateTimeOffset? EndedAt { get; set; }

    /// <summary>Signal qui a ouvert la session.</summary>
    public required string Source { get; init; }
}

/// <summary>Dernier état reçu d'une source. Une ligne par station et par source.</summary>
public sealed class LiveSignal : StationEntity
{
    public required string Source { get; init; }

    public bool Live { get; set; }

    public DateTimeOffset ReceivedAt { get; set; }

    /// <summary>Annoncé par AntennaLive seulement.</summary>
    public bool MicOpen { get; set; }

    /// <summary>Titre en cours au studio : une indication, jamais une preuve de diffusion.</summary>
    public string? Title { get; set; }

    public string? Artist { get; set; }

    /// <summary>
    /// AntennaLive prime tant que son signal a moins de 45 s, puis AzuraCast. Null : aucun signal récent,
    /// on ne change rien.
    /// </summary>
    public static LiveSignal? Pick(IEnumerable<LiveSignal> signals, DateTimeOffset now) => signals
        .Where(signal => now - signal.ReceivedAt < MaxAge)
        .OrderByDescending(signal => signal.Source == LiveSource.Studio)
        .FirstOrDefault();

    public static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(45);
}
