namespace AzuraPortail.Core.Montage;

public static class MontageStatus
{
    /// <summary>Ouverte à tous les monteurs de l'émission, personne ne l'a prise.</summary>
    public const string Open = "open";

    public const string Assigned = "assigned";

    /// <summary>Rendue, attend une décision.</summary>
    public const string Delivered = "delivered";

    /// <summary>Renvoyée au monteur pour correction.</summary>
    public const string Returned = "returned";

    public const string Accepted = "accepted";
    public const string Cancelled = "cancelled";

    /// <summary>Une seule tâche en cours par son.</summary>
    public static readonly string[] Active = [Open, Assigned, Delivered, Returned];

    /// <summary>Le monteur travaille : il peut rendre. C'est aussi là qu'une échéance passée se signale.</summary>
    public static bool IsWorkable(string status) => status is Assigned or Returned;

    public static bool IsActive(string status) => Active.Contains(status);
}

/// <summary>Suivi du rendu en préparation. Nul : rien en cours.</summary>
public static class MontageRenderStatus
{
    public const string Processing = "processing";
    public const string Failed = "failed";
}

public static class MontageRules
{
    public const int MaxInstructionsLength = 2000;
    public const int MaxReasonLength = 500;
    public const int MaxCommentLength = 1000;
    public const int MaxComments = 200;

    /// <summary>Une échéance passée à la saisie serait signalée aussitôt : refusée.</summary>
    public static bool IsValidDue(DateTimeOffset dueAt, DateTimeOffset now) => dueAt > now;

    public static bool IsOverdue(string status, DateTimeOffset dueAt, DateTimeOffset now) =>
        status is MontageStatus.Open or MontageStatus.Assigned or MontageStatus.Returned && dueAt <= now;
}

/// <summary>Un brut confié au montage (CHR-09). Rattaché au son, placé ou non.</summary>
public sealed class MontageTask : StationEntity
{
    public required Guid ShowId { get; init; }

    public required Guid AssetId { get; init; }

    /// <summary>Le brut : toujours la version n° 1, jamais modifiée.</summary>
    public required Guid SourceVersionId { get; init; }

    public required Guid RequestedById { get; init; }

    public Guid? EditorId { get; set; }

    /// <summary>Prise parmi les tâches ouvertes : son monteur peut la relâcher.</summary>
    public bool OpenToAll { get; set; }

    public required string Instructions { get; set; }

    public required DateTimeOffset DueAt { get; set; }

    public string Status { get; set; } = MontageStatus.Open;

    public string? ReturnReason { get; set; }

    public string? RenderStatus { get; set; }

    /// <summary><c>AudioRejection</c> d'un rendu refusé.</summary>
    public string? RenderError { get; set; }

    /// <summary>Fichier du rendu en préparation : un travail dépassé ne le reconnaît plus et s'efface.</summary>
    public Guid? RenderFileId { get; set; }

    /// <summary>Brouillon écoutable, pas encore rendu : la version au volume corrigé.</summary>
    public Guid? DraftVersionId { get; set; }

    /// <summary>Le fichier du monteur derrière ce brouillon. Nul pour une découpe du portail.</summary>
    public Guid? DraftFileVersionId { get; set; }

    /// <summary>Dernière version rendue.</summary>
    public Guid? DeliveredVersionId { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }

    public DateTimeOffset? OverdueAlertedAt { get; set; }
}

/// <summary>Remarque sur une version, à un instant du son ou générale. Jamais recalée sur une autre version.</summary>
public sealed class MontageComment : StationEntity
{
    public required Guid TaskId { get; init; }

    public required Guid AuthorId { get; init; }

    public required Guid VersionId { get; init; }

    public int? PositionMs { get; init; }

    public required string Text { get; init; }
}
