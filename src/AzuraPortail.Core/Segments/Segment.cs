namespace AzuraPortail.Core.Segments;

/// <summary>Réglage de validation d'une émission, ou exception d'une personne (CHR-03).</summary>
public static class ReviewMode
{
    public const string Direct = "direct";
    public const string Review = "review";

    public static bool IsKnown(string mode) => mode is Direct or Review;
}

public static class SegmentStatus
{
    /// <summary>Attend un responsable.</summary>
    public const string Submitted = "submitted";

    /// <summary>Validé, à envoyer au plan.</summary>
    public const string Approved = "approved";

    /// <summary>Dans le plan de diffusion. « Diffusé » se lit sur l'élément du plan, jamais ici.</summary>
    public const string Scheduled = "scheduled";

    public const string Rejected = "rejected";
    public const string Withdrawn = "withdrawn";

    /// <summary>Son périmé avant d'avoir pu passer (CHR-04).</summary>
    public const string Expired = "expired";

    /// <summary>Statuts d'un passage encore à venir ou en cours.</summary>
    public static readonly string[] Open = [Submitted, Approved, Scheduled];
}

/// <summary>Un passage de chronique : un son, une émission, une heure.</summary>
public sealed class Segment : StationEntity
{
    public required Guid ShowId { get; init; }

    public required Guid AuthorId { get; init; }

    /// <summary>Dernière personne à avoir proposé ce contenu : elle ne le valide pas elle-même.</summary>
    public required Guid SubmittedById { get; set; }

    public required Guid AudioAssetId { get; set; }

    public required string Title { get; set; }

    /// <summary>Texte de lancement.</summary>
    public string? Intro { get; set; }

    public required DateTimeOffset DueAt { get; set; }

    /// <summary>Dernier instant où le passage peut commencer.</summary>
    public required DateTimeOffset WindowEnd { get; set; }

    public required string Mode { get; set; }

    /// <summary>Rendez-vous choisi, ou nul pour une heure libre.</summary>
    public Guid? SlotId { get; set; }

    public string Status { get; set; } = SegmentStatus.Submitted;

    /// <summary>Version validée. Seule elle part à l'antenne.</summary>
    public Guid? ApprovedVersionId { get; set; }

    public Guid? DecidedById { get; set; }

    public DateTimeOffset? DecidedAt { get; set; }

    public string? RejectionReason { get; set; }

    public Guid? PlayoutItemId { get; set; }
}

/// <summary>Rendez-vous récurrent d'une émission, en heure locale de la station.</summary>
public sealed class SegmentSlot : StationEntity
{
    public required Guid ShowId { get; init; }

    /// <summary>Jours, un bit par <see cref="DayOfWeek"/> (dimanche = 1).</summary>
    public required int Days { get; init; }

    public required TimeOnly Time { get; init; }

    public required int ToleranceMinutes { get; init; }

    public required string Mode { get; init; }

    /// <summary>Version du son de secours choisie par un responsable. Nulle : la musique continue (CHR-05).</summary>
    public Guid? FallbackVersionId { get; set; }

    public IEnumerable<DayOfWeek> DayList() =>
        Enum.GetValues<DayOfWeek>().Where(day => (Days & (1 << (int)day)) != 0);

    public static int Mask(IEnumerable<DayOfWeek> days) => days.Aggregate(0, (mask, day) => mask | (1 << (int)day));
}

/// <summary>Une date d'un rendez-vous : ce qui a été signalé, et le secours mis au plan.</summary>
public sealed class SlotOccurrence : StationEntity
{
    public required Guid SlotId { get; init; }

    public required DateTimeOffset DueAt { get; init; }

    public DateTimeOffset? AuthorAlertedAt { get; set; }

    public DateTimeOffset? ManagerAlertedAt { get; set; }

    /// <summary>Élément de secours au plan. La chronique attendue le remplace.</summary>
    public Guid? FallbackItemId { get; set; }
}

/// <summary>Exception de validation d'une personne sur une émission.</summary>
public sealed class ShowMemberPolicy : StationEntity
{
    public required Guid ShowId { get; init; }

    public required Guid UserId { get; init; }

    /// <summary>Nul : le réglage de l'émission.</summary>
    public string? ReviewMode { get; set; }

    /// <summary>Validation déléguée à un animateur.</summary>
    public bool CanApprove { get; set; }
}
