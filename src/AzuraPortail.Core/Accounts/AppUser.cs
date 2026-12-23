using AzuraPortail.Core.Access;

namespace AzuraPortail.Core.Accounts;

public sealed class AppUser : StationEntity
{
    /// <summary>En minuscules, unique hors corbeille.</summary>
    public required string Email { get; init; }

    public required string Name { get; set; }

    /// <summary>Nul tant que l'invitation n'est pas acceptée. Jamais journalisé.</summary>
    public string? PasswordHash { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTimeOffset? LastLoginAt { get; set; }

    /// <summary>E-mails de notification regroupés une fois par jour. Sans effet sur la sécurité.</summary>
    public bool EmailDigest { get; set; }

    public List<RoleGrant> Grants { get; } = [];

    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();
}

/// <summary>Un rôle attribué. Effacé pour de bon au retrait : l'historique va au journal des actions.</summary>
public sealed class RoleGrant : StationEntity
{
    public Guid UserId { get; init; }

    public required Role Role { get; init; }

    /// <summary>Nul : toute la station.</summary>
    public Guid? ShowId { get; init; }
}

/// <summary>Session ouverte. Seule l'empreinte du jeton est stockée.</summary>
public sealed class UserSession : StationEntity
{
    public required Guid UserId { get; init; }

    public required byte[] TokenHash { get; init; }

    public required DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    /// <summary>Second facteur franchi, par un code ou un appareil de confiance. Nul : en attente.</summary>
    public DateTimeOffset? OtpPassedAt { get; set; }

    /// <summary>Dernier code saisi dans cette session, exigé récent pour les actions sensibles.</summary>
    public DateTimeOffset? OtpCodeAt { get; set; }
}

/// <summary>Lien à usage unique pour choisir son mot de passe. Un seul par personne.</summary>
public sealed class UserInvitation : StationEntity
{
    public required Guid UserId { get; init; }

    public required byte[] TokenHash { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }
}
