using AzuraPortail.Core.Recordings;

namespace AzuraPortail.Core.Playout;

public static class PlayoutSource
{
    public const string AdBreak = "ad_break";
    public const string Segment = "segment";
    public const string Fallback = "fallback";
    public const string Clock = "clock";
    public const string VoiceTrack = "voice_track";

    /// <summary>Émission voice-trackée préparée (VT-08) ou enregistrée (PAD-04).</summary>
    public const string Show = "show";
}

public static class PlayoutMode
{
    public const string Soft = "soft";
    public const string Strict = "strict";
}

public static class PlayoutStatus
{
    /// <summary>Connu du portail, pas encore reçu par le plugin.</summary>
    public const string Planned = "planned";

    /// <summary>Reçu par le plugin.</summary>
    public const string Synced = "synced";

    /// <summary>Tous les sons sont prouvés, en entier.</summary>
    public const string Aired = "aired";

    public const string Partial = "partial";
    public const string Missed = "missed";
    public const string Cancelled = "cancelled";
}

/// <summary>Élément du plan de diffusion (ADR-6) : une suite de sons, une heure, un mode, une fenêtre.</summary>
public sealed class PlayoutItem : StationEntity
{
    public required string Source { get; set; }

    public Guid? VoiceTrackId { get; set; }

    /// <summary>Liste préparée que cet élément diffuse. Nul si elle a été effacée depuis.</summary>
    public Guid? PreparedShowId { get; set; }

    /// <summary>Émission enregistrée que cet élément diffuse (PAD-04).</summary>
    public Guid? RecordingId { get; set; }

    /// <summary>Déroulé prévu d'une émission enregistrée, figé avec elle.</summary>
    public AiringPlan? Airing { get; set; }

    public required string Label { get; set; }

    public required DateTimeOffset DueAt { get; set; }

    /// <summary>Dernier instant où l'élément peut commencer.</summary>
    public required DateTimeOffset WindowEnd { get; set; }

    public required string Mode { get; set; }

    /// <summary>Déduite de la source et du mode par <see cref="PlayoutRules.PriorityOf"/>.</summary>
    public required int Priority { get; set; }

    public string Status { get; set; } = PlayoutStatus.Planned;

    /// <summary>Révision du plan qui a porté l'élément au plugin la première fois.</summary>
    public long? Revision { get; set; }

    /// <summary>Code du refus par AzuraCast, par exemple un son inconnu. L'élément est écarté du plan envoyé.</summary>
    public string? Issue { get; set; }

    /// <summary>Un son a été coupé par une heure stricte, puis repris.</summary>
    public bool Interrupted { get; set; }

    /// <summary>Commencé au studio : le H24 ne doit plus le jouer.</summary>
    public DateTimeOffset? StudioStartedAt { get; set; }

    /// <summary>
    /// Écran confié au studio (ADR-46) : retiré du H24, il n'y revient que si le studio rend l'antenne sans
    /// l'avoir commencé.
    /// </summary>
    public DateTimeOffset? StudioHeldAt { get; set; }

    /// <summary>Date du dernier jugement, ou de l'annulation.</summary>
    public DateTimeOffset? SettledAt { get; set; }

    public List<PlayoutItemMedia> Media { get; } = [];

    /// <summary>
    /// Titre de la bibliothèque, joué avec ses repères : horloge, enchaînement (VT-03) ou émission préparée (VT-08).
    /// </summary>
    public bool IsMusic(PlayoutItemMedia media) =>
        Source == PlayoutSource.Clock
        || (Source is PlayoutSource.VoiceTrack or PlayoutSource.Show && media.AudioVersionId is null);

    /// <summary>Émission enregistrée : des parties entières, et des écrans aux seules coupures choisies.</summary>
    public bool IsRecorded => Airing is not null;

    public TimeSpan Duration => TimeSpan.FromMilliseconds(Media.Sum(m => (long)m.DurationMs));
}

/// <summary>Un son d'un élément.</summary>
public sealed class PlayoutItemMedia : Entity
{
    public Guid ItemId { get; init; }

    /// <summary>Ordre dans l'élément, à partir de 0.</summary>
    public required int Position { get; init; }

    /// <summary>Identifiant unique AzuraCast.</summary>
    public required string MediaRef { get; init; }

    public required string Title { get; init; }

    public string? Artist { get; init; }

    public required int DurationMs { get; init; }

    /// <summary>Fichier du portail dont vient ce son. Rempli à partir du placement (04c).</summary>
    public Guid? AudioVersionId { get; init; }

    /// <summary>Ligne de la liste préparée dont vient ce son.</summary>
    public Guid? PreparedItemId { get; init; }

    /// <summary>Partie de l'émission enregistrée dont vient ce son.</summary>
    public Guid? RecordingPartId { get; init; }

    public int? VoiceLeadMs { get; init; }

    public int? NextLeadMs { get; init; }

    public int? MusicDuckDb { get; init; }

    /// <summary>Calage d'une voix d'émission préparée sur ses deux titres. Nul : à la suite.</summary>
    public VoiceMix? Mix
    {
        get => (VoiceLeadMs, NextLeadMs, MusicDuckDb) is ({ } voice, { } next, { } duck) ? new(voice, next, duck) : null;
        init => (VoiceLeadMs, NextLeadMs, MusicDuckDb) = (value?.VoiceLeadMs, value?.NextLeadMs, value?.MusicDuckDb);
    }

    /// <summary>
    /// Nul tant que rien n'est jugé, puis <c>aired</c>, <c>partial</c> ou <c>missed</c>. <c>cancelled</c> : titre
    /// d'une émission préparée resté en fin de liste, ou partie d'une émission enregistrée, le créneau étant plein.
    /// </summary>
    public string? Status { get; set; }

    /// <summary>Durée prouvée par le journal.</summary>
    public int? PlayedMs { get; set; }
}

/// <summary>État de l'envoi du plan. Une ligne par station, qui sert aussi de verrou.</summary>
public sealed class PlayoutState : StationEntity
{
    /// <summary>Dernière révision utilisée, même si l'envoi a échoué.</summary>
    public long Revision { get; set; }

    /// <summary>Changement pas encore reçu par le plugin.</summary>
    public bool HasChanges { get; set; }

    /// <summary>Dernier plan accepté par le plugin.</summary>
    public DateTimeOffset? SentAt { get; set; }
}
