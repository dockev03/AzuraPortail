namespace AzuraPortail.Core.Access;

/// <summary>Lignes de la matrice de SECURITY.md.</summary>
public enum PortalAction
{
    SubmitSegments,
    ViewOthersSegments,
    ApproveSegments,
    Rundown,
    PublishSchedule,
    MusicLibrary,
    Campaigns,
    ListenArchive,
    ModerateMessages,
    ManageSettings,
    ApproveCampaigns,
    AdBreaks,

    /// <summary>Ses disponibilités, ses absences, ses remplacements.</summary>
    Planning,

    /// <summary>Voir toute l'équipe, saisir pour autrui, approuver un remplacement.</summary>
    ManagePlanning,

    BookStudio,

    /// <summary>Annuler la réservation d'autrui.</summary>
    ManageBookings,

    /// <summary>Tranches et seuils de la part francophone.</summary>
    QuotaRules,

    /// <summary>Statistiques d'audience (PIL-01).</summary>
    Statistics,

    /// <summary>Relevé des titres diffusés et ses formats d'export (PIL-03).</summary>
    AirLog,
}

public enum AccessLevel
{
    None,
    Read,
    Write,
}

/// <summary>Ce que l'appelant doit avoir vérifié avant que le droit s'applique.</summary>
public enum AccessCondition
{
    /// <summary>Aucune : « oui » ou « lecture ».</summary>
    None,

    /// <summary>« Ses émissions » : l'action vise toujours une émission précise.</summary>
    ShowOnly,

    AssignedTask,
    ApprovalDelegated,
    OwnAiring,
    CampaignExtract,
}

/// <summary>Une case de la matrice.</summary>
public readonly record struct AccessRule(AccessLevel Level, AccessCondition Condition = AccessCondition.None);

/// <summary>Matrice des droits de SECURITY.md. Toute case absente vaut « non ».</summary>
public static class AccessMatrix
{
    private static readonly AccessRule _no = new(AccessLevel.None);
    private static readonly AccessRule _yes = new(AccessLevel.Write);
    private static readonly AccessRule _read = new(AccessLevel.Read);
    private static readonly AccessRule _ownShows = new(AccessLevel.Write, AccessCondition.ShowOnly);

    public static AccessRule For(PortalAction action, Role role) => (action, role) switch
    {
        (_, Role.Admin) => _yes,

        (PortalAction.SubmitSegments, Role.Contributor or Role.Host) => _ownShows,
        (PortalAction.SubmitSegments, Role.StationManager) => _yes,

        (PortalAction.ViewOthersSegments, Role.Editor) => new(AccessLevel.Write, AccessCondition.AssignedTask),
        (PortalAction.ViewOthersSegments, Role.Host) => _ownShows,
        (PortalAction.ViewOthersSegments, Role.StationManager) => _yes,

        (PortalAction.ApproveSegments, Role.Host) => new(AccessLevel.Write, AccessCondition.ApprovalDelegated),
        (PortalAction.ApproveSegments, Role.StationManager) => _yes,

        (PortalAction.Rundown, Role.Contributor or Role.MusicProgrammer) => _read,
        (PortalAction.Rundown, Role.Host) => _ownShows,
        (PortalAction.Rundown, Role.StationManager) => _yes,

        (PortalAction.PublishSchedule, Role.StationManager) => _yes,

        (PortalAction.MusicLibrary, Role.Host or Role.StationManager) => _read,
        (PortalAction.MusicLibrary, Role.MusicProgrammer) => _yes,

        (PortalAction.Campaigns, Role.StationManager) => _read,
        (PortalAction.Campaigns, Role.Sales) => _yes,

        (PortalAction.ApproveCampaigns, Role.StationManager) => _yes,

        (PortalAction.AdBreaks, Role.StationManager) => _yes,
        (PortalAction.AdBreaks, Role.Sales) => _read,

        (PortalAction.ListenArchive, Role.Contributor) => new(AccessLevel.Write, AccessCondition.OwnAiring),
        (PortalAction.ListenArchive, Role.Host) => _ownShows,
        (PortalAction.ListenArchive, Role.StationManager) => _yes,
        (PortalAction.ListenArchive, Role.Sales) => new(AccessLevel.Write, AccessCondition.CampaignExtract),

        (PortalAction.ModerateMessages, Role.Host) => _ownShows,
        (PortalAction.ModerateMessages, Role.StationManager) => _yes,

        (PortalAction.Planning, Role.Host) => _ownShows,
        (PortalAction.Planning, Role.StationManager) => _yes,

        (PortalAction.ManagePlanning, Role.StationManager) => _yes,

        (PortalAction.BookStudio, Role.Contributor or Role.Editor or Role.Host or Role.StationManager) => _yes,

        (PortalAction.ManageBookings, Role.StationManager) => _yes,

        (PortalAction.QuotaRules, Role.StationManager) => _yes,

        (PortalAction.Statistics, Role.Host) => _ownShows,
        (PortalAction.Statistics, Role.StationManager) => _yes,

        (PortalAction.AirLog, Role.MusicProgrammer or Role.StationManager) => _yes,

        _ => _no,
    };

    /// <summary>Rôles qui exigent la double authentification (SOC-05, ADR-12).</summary>
    public static bool RequiresOtp(Role role) => role is Role.Admin or Role.StationManager;

    /// <summary>Le rôle admin vaut toujours pour toute la station.</summary>
    public static bool CanBeLimitedToShow(Role role) => role != Role.Admin;
}
