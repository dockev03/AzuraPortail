namespace AzuraPortail.Core.Planning;

/// <summary>Plage hebdomadaire où une personne peut remplacer, en heure locale. Purement indicative.</summary>
public sealed class Availability : StationEntity
{
    public required Guid UserId { get; init; }

    /// <summary>Un bit par jour, dimanche = 1.</summary>
    public required int Days { get; init; }

    public required TimeOnly From { get; init; }

    /// <summary>Fin exclue. 00:00 : minuit.</summary>
    public required TimeOnly To { get; init; }

    public IEnumerable<DayOfWeek> DayList() =>
        Enum.GetValues<DayOfWeek>().Where(day => (Days & (1 << (int)day)) != 0);
}

/// <summary>Absence en jours entiers de la station, bornes comprises. Aucun motif n'est gardé.</summary>
public sealed class Absence : StationEntity
{
    public required Guid UserId { get; init; }

    public required DateOnly From { get; init; }

    public required DateOnly To { get; init; }
}

public static class ReplacementStatus
{
    /// <summary>Attend la réponse du collègue.</summary>
    public const string Proposed = "proposed";

    /// <summary>Accepté par le collègue, attend le responsable.</summary>
    public const string Accepted = "accepted";

    public const string Approved = "approved";

    /// <summary>Refusé par le collègue.</summary>
    public const string Declined = "declined";

    /// <summary>Refusé par le responsable.</summary>
    public const string Rejected = "rejected";

    public const string Cancelled = "cancelled";

    /// <summary>Le créneau a commencé sans approbation.</summary>
    public const string Expired = "expired";

    /// <summary>Caduc : le créneau a disparu, ou l'une des deux personnes ne peut plus le tenir.</summary>
    public const string Lapsed = "lapsed";

    public static readonly string[] Active = [Proposed, Accepted, Approved];

    public static readonly string[] Pending = [Proposed, Accepted];
}

/// <summary>Remplacement d'une personne sur un créneau désigné comme un conducteur (ADR-36).</summary>
public sealed class Replacement : StationEntity
{
    public required Guid ShowId { get; init; }

    public required DateOnly Date { get; init; }

    /// <summary>Clé du créneau de la semaine type, ou de l'exception qui l'ajoute.</summary>
    public required Guid SlotKey { get; init; }

    /// <summary>Horaire accepté, en heure locale.</summary>
    public required TimeOnly Time { get; set; }

    public required int DurationMinutes { get; set; }

    /// <summary>Personne remplacée.</summary>
    public required Guid AbsentId { get; init; }

    public required Guid SubstituteId { get; init; }

    public required string Status { get; set; }

    public DateTimeOffset? AnsweredAt { get; set; }

    public Guid? DecidedById { get; set; }

    public DateTimeOffset? DecidedAt { get; set; }

    public DateTimeOffset? RemindedAt { get; set; }
}

/// <summary>Réservation du studio. La base refuse deux réservations qui se chevauchent.</summary>
public sealed class StudioBooking : StationEntity
{
    public required Guid UserId { get; init; }

    public required DateTimeOffset StartsAt { get; init; }

    public required DateTimeOffset EndsAt { get; init; }

    public required string Reason { get; init; }

    /// <summary>Un direct publié après coup tombe dessus, et les personnes concernées le savent.</summary>
    public DateTimeOffset? ConflictNotifiedAt { get; set; }
}

/// <summary>Adresse iCal personnelle. Seule l'empreinte du jeton est gardée.</summary>
public sealed class CalendarFeed : StationEntity
{
    public required Guid UserId { get; init; }

    public required byte[] TokenHash { get; set; }

    public DateTimeOffset IssuedAt { get; set; }
}

public static class PlanningErrors
{
    public const string NotFound = "not_found";
    public const string Forbidden = "forbidden";
    public const string Invalid = "planning_invalid";
    public const string AbsenceOverlap = "planning_absence_overlap";
    public const string Shift = "planning_shift";
    public const string Substitute = "planning_substitute";
    public const string Exists = "planning_exists";
    public const string State = "planning_state";
    public const string SelfApproval = "planning_self_approval";
    public const string BookingInvalid = "booking_invalid";
    public const string BookingLive = "booking_live";
    public const string BookingOverlap = "booking_overlap";
}
