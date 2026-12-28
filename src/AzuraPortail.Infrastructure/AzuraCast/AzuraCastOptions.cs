namespace AzuraPortail.Infrastructure.AzuraCast;

/// <summary>Liaison avec AzuraCast, section de configuration « AzuraCast ».</summary>
public sealed class AzuraCastOptions
{
    public const string SectionName = "AzuraCast";

    /// <summary>Racine du site AzuraCast, sans « /api ».</summary>
    public string? BaseUrl { get; set; }

    /// <summary><see cref="BaseUrl"/> en adresse http(s) terminée par « / », ou null si elle ne l'est pas.</summary>
    public Uri? Root =>
        Uri.TryCreate(BaseUrl?.TrimEnd('/') + "/", UriKind.Absolute, out var url)
        && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps)
            ? url
            : null;

    public int StationId { get; set; }

    /// <summary>Clé du compte dédié au portail. Jamais journalisée.</summary>
    public string? ApiKey { get; set; }

    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);

    public int UploadChunkBytes { get; set; } = 2 * 1024 * 1024;
}
