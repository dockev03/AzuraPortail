namespace AzuraPortail.Api;

/// <summary>Section « Portal » de la configuration.</summary>
public sealed class PortalOptions
{
    public const string Section = "Portal";

    /// <summary>Adresse publique du site, utilisée dans les liens d'invitation.</summary>
    public Uri? PublicUrl { get; set; }

    /// <summary>
    /// Réseaux (CIDR) du reverse proxy autorisé à transmettre l'adresse du visiteur. En plus de la
    /// machine locale.
    /// </summary>
    public string[] TrustedProxies { get; set; } = [];

    /// <summary>Jeton après « # » : il n'est jamais envoyé au serveur ni écrit dans ses journaux.</summary>
    public string InvitationLink(string token)
    {
        if (PublicUrl is not { IsAbsoluteUri: true, Scheme: "http" or "https" })
        {
            throw new InvalidOperationException("Réglage 'Portal:PublicUrl' absent ou invalide.");
        }

        return new Uri(PublicUrl, "/invitation#" + token).AbsoluteUri;
    }
}
