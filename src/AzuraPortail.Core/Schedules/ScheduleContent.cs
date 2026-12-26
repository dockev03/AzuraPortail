namespace AzuraPortail.Core.Schedules;

public sealed record SlotContent(
    Guid Key, DayOfWeek Day, TimeOnly Time, int DurationMinutes, string Kind, Guid? ShowId = null, Guid? ClockId = null);

/// <summary>Les cinq derniers champs décrivent ce qui passe : absents pour une annulation.</summary>
public sealed record ExceptionContent(
    Guid Key,
    DateOnly Date,
    string Action,
    Guid? SlotKey = null,
    TimeOnly? Time = null,
    int? DurationMinutes = null,
    string? Kind = null,
    Guid? ShowId = null,
    Guid? ClockId = null);

/// <summary>Contenu d'une version, sans la base.</summary>
public sealed record ScheduleContent(IReadOnlyList<SlotContent> Slots, IReadOnlyList<ExceptionContent> Exceptions)
{
    public static readonly ScheduleContent Empty = new([], []);
}

public static class ScheduleIssueType
{
    /// <summary>Bloque la publication.</summary>
    public const string Overlap = "overlap";

    /// <summary>À confirmer : la musique H24 prend le relais.</summary>
    public const string Gap = "gap";

    /// <summary>Exception dont le créneau n'existe plus à cette date. Bloque la publication.</summary>
    public const string Orphan = "orphan";

    /// <summary>Émission désactivée depuis. Bloque la publication.</summary>
    public const string Inactive = "inactive";

    /// <summary>Créneau entièrement dans l'heure supprimée d'un passage à l'heure d'été : simple avertissement.</summary>
    public const string Skipped = "skipped";
}

/// <summary>
/// <paramref name="Date"/> nulle : la semaine type. <paramref name="Keys"/> : créneaux ou exceptions en cause.
/// </summary>
public sealed record ScheduleIssue(
    string Type, DayOfWeek Day, DateOnly? Date, TimeOnly Time, int DurationMinutes, IReadOnlyList<Guid> Keys);

/// <summary>Ce qui est prévu à une date, en heure locale.</summary>
/// <param name="Key">Clé du créneau, ou de l'exception qui le remplace ou l'ajoute.</param>
/// <param name="Date">Date locale où le bloc commence, même s'il finit le lendemain.</param>
public sealed record PlannedBlock(
    Guid Key, DateOnly Date, TimeOnly Time, int DurationMinutes, string Kind, Guid? ShowId, bool IsException,
    Guid? ClockId = null);

/// <summary>Un bloc placé sur la ligne du temps réelle. Fin exclue.</summary>
public sealed record AiringBlock(PlannedBlock Planned, DateTimeOffset StartUtc, DateTimeOffset EndUtc);

/// <summary>Un ajout n'a pas d'avant, un retrait n'a pas d'après.</summary>
public sealed record Change<T>(T? Before, T? After)
    where T : class;

public sealed record ScheduleDiff(
    IReadOnlyList<Change<SlotContent>> Slots, IReadOnlyList<Change<ExceptionContent>> Exceptions)
{
    public bool IsEmpty => Slots.Count == 0 && Exceptions.Count == 0;
}
