using System.Net;

namespace AzuraPortail.Infrastructure.AzuraCast;

/// <summary>Codes d'erreur stables. Les quatre derniers viennent du plugin.</summary>
public static class AzuraCastErrors
{
    public const string NotConfigured = "azuracast_not_configured";
    public const string Unreachable = "azuracast_unreachable";
    public const string Timeout = "azuracast_timeout";
    public const string Unauthorized = "azuracast_unauthorized";
    public const string NotFound = "azuracast_not_found";
    public const string Rejected = "azuracast_rejected";
    public const string InvalidResponse = "azuracast_invalid_response";
    public const string StaleRevision = "stale_revision";
    public const string UnknownMedia = "unknown_media";
    public const string ItemStarted = "item_started";
    public const string UnsupportedMode = "unsupported_mode";
}

public sealed class AzuraCastException(
    string code,
    string message,
    HttpStatusCode? status = null,
    IReadOnlyList<string>? media = null,
    Exception? inner = null)
    : Exception(message, inner)
{
    public string Code { get; } = code;

    public HttpStatusCode? Status { get; } = status;

    /// <summary>Médias inconnus, pour <see cref="AzuraCastErrors.UnknownMedia"/>.</summary>
    public IReadOnlyList<string> Media { get; } = media ?? [];
}
