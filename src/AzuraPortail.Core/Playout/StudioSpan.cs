namespace AzuraPortail.Core.Playout;

/// <summary>
/// Période pendant laquelle le studio a annoncé le même état du micro, d'après l'heure de réception de ses états
/// (PIL-05). Entre deux périodes, le micro n'est pas suivi.
/// </summary>
public sealed class StudioSpan : StationEntity
{
    public required DateTimeOffset StartedAt { get; init; }

    public required DateTimeOffset EndedAt { get; set; }

    public required bool MicOpen { get; init; }
}
