namespace AzuraPortail.Api;

/// <summary>Codes d'erreur stables, traduits côté web.</summary>
public static class ApiErrors
{
    public const string CodeKey = "code";
    public const string DatabaseUnavailable = "database_unavailable";
    public const string NotFound = "not_found";
    public const string Unexpected = "unexpected_error";

    public static string DefaultCode(int? status) =>
        status == StatusCodes.Status404NotFound ? NotFound : Unexpected;
}
