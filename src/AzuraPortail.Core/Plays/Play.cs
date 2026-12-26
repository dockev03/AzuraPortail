namespace AzuraPortail.Core.Plays;

public static class PlayOrigin
{
    public const string H24 = "h24";
    public const string Studio = "studio";
}

/// <summary>
/// Passage réel du journal unique (STU-02). « Diffusé » vient d'AzuraCast ou d'AntennaLive, jamais du planning.
/// </summary>
public sealed class Play : StationEntity
{
    public const int MaxTextLength = 300;

    /// <summary>Un ISRC a 12 caractères, 15 avec ses tirets.</summary>
    public const int MaxIsrcLength = 15;

    /// <summary>Identifiant du passage, unique par station : un renvoi ne crée pas de seconde ligne.</summary>
    public required string EventId { get; init; }

    public required string Origin { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    public required DateTimeOffset EndedAt { get; init; }

    /// <summary>Identifiant unique AzuraCast du son. Nul pour un titre musical sans fichier connu.</summary>
    public string? MediaRef { get; init; }

    /// <summary>Élément du plan joué, nul pour un titre choisi par l'AutoDJ.</summary>
    public Guid? PlanItemId { get; init; }

    /// <summary>Position dans l'élément du plan, à partir de 0.</summary>
    public int? MediaPosition { get; init; }

    public string? Title { get; init; }

    public string? Artist { get; init; }

    /// <summary>Chiffre de l'historique d'AzuraCast, gardé tel quel et jamais affiché (ADR-59).</summary>
    public int? Listeners { get; init; }

    public bool Live { get; init; }

    /// <summary>Fichier du portail joué par le studio.</summary>
    public Guid? AudioVersionId { get; init; }

    public string? Isrc { get; init; }

    /// <summary>Empreinte du contenu envoyé par le studio : distingue un renvoi d'un conflit.</summary>
    public string? Fingerprint { get; init; }
}

/// <summary>Position de lecture d'une source de passages. Une ligne par station et par source.</summary>
public sealed class PlayCursor : StationEntity
{
    public required string Source { get; init; }

    /// <summary>Curseur à renvoyer à la source. Nul : depuis le début.</summary>
    public string? Cursor { get; set; }

    /// <summary>Dernier contact réussi avec la source.</summary>
    public DateTimeOffset? LastSuccessAt { get; set; }
}

public static class PlayGapStatus
{
    public const string Open = "open";
    public const string Filled = "filled";
    public const string Lost = "lost";
}

/// <summary>Période où la collecte n'a pas pu lire la source : ouverte, comblée, ou perdue.</summary>
public sealed class PlayGap : StationEntity
{
    public required DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset? EndedAt { get; set; }

    public string Status { get; set; } = PlayGapStatus.Open;
}
