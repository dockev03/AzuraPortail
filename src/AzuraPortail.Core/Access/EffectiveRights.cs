namespace AzuraPortail.Core.Access;

/// <summary>Un rôle attribué. <paramref name="ShowId"/> nul : toute la station.</summary>
public readonly record struct Grant(Role Role, Guid? ShowId);

/// <summary>Droits réels d'une personne à un instant donné. Tout ce qui n'est pas accordé est refusé.</summary>
public sealed class EffectiveRights
{
    private readonly Grant[] _grants;

    public EffectiveRights(IEnumerable<Grant> grants, bool otpActive)
    {
        _grants = [.. grants];
        OtpSetupRequired = !otpActive && _grants.Any(grant => AccessMatrix.RequiresOtp(grant.Role));
        if (OtpSetupRequired)
        {
            // Accès limité à l'activation de l'OTP : aucun droit, même ceux des autres rôles.
            _grants = [];
        }
    }

    public bool OtpSetupRequired { get; }

    public bool IsAdmin => _grants.Any(grant => grant.Role == Role.Admin);

    /// <summary>
    /// <paramref name="showId"/> nul : action sur toute la station. <paramref name="verified"/> :
    /// condition que l'appelant a contrôlée lui-même (tâche confiée, délégation...).
    /// </summary>
    public bool Allows(
        PortalAction action,
        AccessLevel level,
        Guid? showId = null,
        AccessCondition verified = AccessCondition.None) =>
        level != AccessLevel.None && _grants.Any(grant =>
        {
            var rule = AccessMatrix.For(action, grant.Role);
            return rule.Level >= level && Covers(grant, showId) && rule.Condition switch
            {
                AccessCondition.None => true,
                AccessCondition.ShowOnly => showId is not null,
                _ => rule.Condition == verified,
            };
        });

    /// <summary>
    /// Droit pour au moins une portée : écrire ce qui est à soi (planning, réservation), ou lire ce qui
    /// n'appartient à aucune émission (bibliothèque).
    /// </summary>
    public bool AllowsSomewhere(PortalAction action, AccessLevel level = AccessLevel.Write) =>
        level != AccessLevel.None && _grants.Any(grant => AccessMatrix.For(action, grant.Role).Level >= level);

    /// <summary>Le rôle est attribué pour cette émission, ou pour toute la station.</summary>
    public bool HasRole(Role role, Guid showId) =>
        _grants.Any(grant => grant.Role == role && Covers(grant, showId));

    /// <summary>L'émission est visible dès qu'un rôle la couvre.</summary>
    public bool CanSeeShow(Guid showId) => _grants.Any(grant => Covers(grant, showId));

    private static bool Covers(Grant grant, Guid? showId) => grant.ShowId is null || grant.ShowId == showId;
}
