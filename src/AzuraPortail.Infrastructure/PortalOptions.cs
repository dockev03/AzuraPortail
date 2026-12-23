namespace AzuraPortail.Infrastructure;

/// <summary>Section « Portal » de la configuration, lue par l'API et le worker.</summary>
public sealed class PortalOptions
{
    public const string Section = "Portal";

    /// <summary>Adresse publique du site, utilisée dans les liens envoyés.</summary>
    public Uri? PublicUrl { get; set; }

    /// <summary>
    /// Réseaux (CIDR) du reverse proxy autorisé à transmettre l'adresse du visiteur. En plus de la
    /// machine locale.
    /// </summary>
    public string[] TrustedProxies { get; set; } = [];

    /// <summary>Clé de 32 octets en base64, hors de la base : chiffre les secrets qu'elle contient.</summary>
    public string? SecretKey { get; set; }

    /// <summary>Jeton après « # » : il n'est jamais envoyé au serveur ni écrit dans ses journaux.</summary>
    public string InvitationLink(string token) => Link("/invitation#" + token);

    public string Link(string path)
    {
        if (PublicUrl is not { IsAbsoluteUri: true, Scheme: "http" or "https" })
        {
            throw new InvalidOperationException("Réglage 'Portal:PublicUrl' absent ou invalide.");
        }

        return new Uri(PublicUrl, path).AbsoluteUri;
    }
}
