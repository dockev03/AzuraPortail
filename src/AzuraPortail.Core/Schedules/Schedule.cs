namespace AzuraPortail.Core.Schedules;

public static class ScheduleStatus
{
    /// <summary>En préparation : aucun effet hors de l'éditeur.</summary>
    public const string Draft = "draft";

    /// <summary>Publiée, jamais modifiée ensuite. La dernière fait référence.</summary>
    public const string Published = "published";
}

/// <summary>Type de ce qui passe. Donne sa couleur au créneau (UI.md).</summary>
public static class ScheduleKind
{
    public const string Live = "live";
    public const string Recorded = "recorded";
    public const string Music = "music";

    public static bool IsKnown(string? kind) => kind is Live or Recorded or Music;
}

public static class ExceptionAction
{
    public const string Add = "add";
    public const string Replace = "replace";
    public const string Cancel = "cancel";
}

/// <summary>Une version de la grille : semaine type et exceptions. Un seul brouillon par station.</summary>
public sealed class ScheduleVersion : StationEntity
{
    public string Status { get; set; } = ScheduleStatus.Draft;

    /// <summary>Augmente à chaque enregistrement : deux personnes ne s'écrasent pas.</summary>
    public int Revision { get; set; }

    /// <summary>Dernière personne à avoir enregistré, puis celle qui a publié.</summary>
    public required Guid AuthorId { get; set; }

    /// <summary>Nul tant que la version n'est pas publiée.</summary>
    public int? Number { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }

    public List<TemplateSlot> Slots { get; } = [];

    public List<ScheduleException> Exceptions { get; } = [];

    public ScheduleContent ToContent() => new(
        [.. Slots.Select(s => new SlotContent(s.Key, s.Day, s.Time, s.DurationMinutes, s.Kind, s.ShowId, s.ClockId))
            .OrderBy(s => ScheduleRules.WeekMinute(s.Day, s.Time)).ThenBy(s => s.Key)],
        [.. Exceptions.Select(e => new ExceptionContent(
                e.Key, e.Date, e.Action, e.SlotKey, e.Time, e.DurationMinutes, e.Kind, e.ShowId, e.ClockId))
            .OrderBy(e => e.Date).ThenBy(e => e.Time).ThenBy(e => e.Key)]);
}

/// <summary>Créneau de la semaine type, en heure locale de la station.</summary>
public sealed class TemplateSlot : StationEntity
{
    public Guid VersionId { get; init; }

    /// <summary>Identité du créneau, gardée d'une version à l'autre.</summary>
    public required Guid Key { get; init; }

    public required DayOfWeek Day { get; init; }

    public required TimeOnly Time { get; init; }

    public required int DurationMinutes { get; init; }

    public required string Kind { get; init; }

    /// <summary>Facultative pour la musique.</summary>
    public Guid? ShowId { get; init; }

    /// <summary>Heure type (MUS-04), pour la musique seulement. Nulle : l'AutoDJ d'AzuraCast.</summary>
    public Guid? ClockId { get; init; }
}

/// <summary>Écart à la semaine type pour une date.</summary>
public sealed class ScheduleException : StationEntity
{
    public Guid VersionId { get; init; }

    public required Guid Key { get; init; }

    /// <summary>Date locale où commence le créneau visé ou ajouté.</summary>
    public required DateOnly Date { get; init; }

    public required string Action { get; init; }

    /// <summary>Clé du créneau remplacé ou annulé. Nulle pour un ajout.</summary>
    public Guid? SlotKey { get; init; }

    public TimeOnly? Time { get; init; }

    public int? DurationMinutes { get; init; }

    public string? Kind { get; init; }

    public Guid? ShowId { get; init; }

    public Guid? ClockId { get; init; }
}
