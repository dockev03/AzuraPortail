using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Montage;

namespace AzuraPortail.Infrastructure.Montage;

public enum MontageSeat
{
    /// <summary>Comme si la tâche n'existait pas.</summary>
    None,

    /// <summary>Monteur de l'émission devant une tâche ouverte : il lit et écoute le brut.</summary>
    Offered,

    /// <summary>Monteur de la tâche en cours.</summary>
    Editor,

    /// <summary>Monteur d'une tâche acceptée : une ligne d'historique, sans son.</summary>
    PastEditor,

    /// <summary>Décide : propriétaire autorisé à déposer, responsable d'antenne, admin.</summary>
    Manager,
}

/// <summary>Qui voit quoi d'une tâche (SECURITY.md). Une personne peut cumuler les deux places.</summary>
public static class MontageAccess
{
    /// <summary>La même règle que pour choisir la version d'un son.</summary>
    public static bool CanManage(Guid userId, EffectiveRights rights, AudioAsset asset) =>
        asset.ShowId is { } showId
        && ((asset.OwnerId == userId && rights.Allows(PortalAction.SubmitSegments, AccessLevel.Write, showId))
            || rights.Allows(PortalAction.ApproveSegments, AccessLevel.Write, showId));

    /// <summary>Peut se voir confier un montage de cette émission.</summary>
    public static bool CanMount(EffectiveRights rights, Guid showId) =>
        rights.HasRole(Role.Editor, showId) || rights.IsAdmin;

    public static bool IsEditorOf(Guid userId, EffectiveRights rights, MontageTask task) =>
        task.EditorId == userId && CanMount(rights, task.ShowId)
        && rights.Allows(PortalAction.ViewOthersSegments, AccessLevel.Write, task.ShowId,
            AccessCondition.AssignedTask);

    public static MontageSeat SeatOf(Guid userId, EffectiveRights rights, MontageTask task, AudioAsset asset)
    {
        if (CanManage(userId, rights, asset))
        {
            return MontageSeat.Manager;
        }

        if (IsEditorOf(userId, rights, task))
        {
            return task.Status switch
            {
                MontageStatus.Accepted => MontageSeat.PastEditor,
                MontageStatus.Cancelled => MontageSeat.None,
                _ => MontageSeat.Editor,
            };
        }

        return task.Status == MontageStatus.Open && rights.HasRole(Role.Editor, task.ShowId)
            ? MontageSeat.Offered
            : MontageSeat.None;
    }
}
