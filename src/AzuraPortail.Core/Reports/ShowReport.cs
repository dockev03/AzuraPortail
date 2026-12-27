namespace AzuraPortail.Core.Reports;

/// <summary>Trace d'un rapport d'émission envoyé (PIL-05) : un seul par créneau. Le PDF n'est pas gardé.</summary>
public sealed class ShowReport : StationEntity
{
    /// <summary>Clé du bloc de la grille publiée, comme pour un conducteur.</summary>
    public required Guid BlockKey { get; init; }

    /// <summary>Date locale de la station à laquelle le bloc commence.</summary>
    public required DateOnly Date { get; init; }

    public required Guid ShowId { get; init; }

    /// <summary>Zéro : aucun animateur à qui l'envoyer.</summary>
    public required int Recipients { get; init; }

    /// <summary>Faux : le rapport envoyé signalait des données manquantes.</summary>
    public required bool IsComplete { get; init; }
}
