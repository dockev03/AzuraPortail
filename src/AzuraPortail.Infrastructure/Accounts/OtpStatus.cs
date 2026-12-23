namespace AzuraPortail.Infrastructure.Accounts;

/// <summary>Dit si la double authentification d'une personne est active.</summary>
public interface IOtpStatus
{
    Task<bool> IsActiveAsync(Guid userId, CancellationToken cancellationToken);
}

/// <summary>
/// En attendant SOC-05 (étape 01e) : personne n'a d'OTP, donc aucun droit d'admin ni de responsable
/// d'antenne ne s'applique. Pas de réglage pour l'éviter.
/// </summary>
public sealed class OtpNotAvailable : IOtpStatus
{
    public Task<bool> IsActiveAsync(Guid userId, CancellationToken cancellationToken) => Task.FromResult(false);
}
