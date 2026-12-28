namespace AzuraPortail.Infrastructure.AzuraCast;

/// <summary>Liaison avec AzuraCast, section de configuration « AzuraCast ».</summary>
public sealed class AzuraCastOptions
{
    public const string SectionName = "AzuraCast";

    /// <summary>Racine du site AzuraCast, sans « /api ».</summary>
    public string? BaseUrl { get; set; }

    /// <summary>Réseau interne de confiance : la clé d'API peut y circuler sans chiffrement.</summary>
    public bool AllowHttp { get; set; }

    /// <summary>L'hôte Docker : la requête ne quitte pas la machine.</summary>
    private const string DockerHost = "host.docker.internal";

    /// <summary>
    /// <see cref="BaseUrl"/> terminée par « / », ou null si elle est refusée : https, ou http vers la machine
    /// même ou un réseau explicitement autorisé.
    /// </summary>
    public Uri? Root =>
        Uri.TryCreate(BaseUrl?.TrimEnd('/') + "/", UriKind.Absolute, out var url)
        && (url.Scheme == Uri.UriSchemeHttps
            || (url.Scheme == Uri.UriSchemeHttp && (AllowHttp || url.IsLoopback || url.Host == DockerHost)))
            ? url
            : null;

    public int StationId { get; set; }

    /// <summary>Clé du compte dédié au portail. Jamais journalisée.</summary>
    public string? ApiKey { get; set; }

    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);

    public int UploadChunkBytes { get; set; } = 2 * 1024 * 1024;
}
