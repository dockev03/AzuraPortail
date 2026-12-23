namespace AzuraPortail.Infrastructure.AzuraCast;

/// <summary>Le portail n'écrit que sous <c>portail/</c> (docs/INTEGRATIONS.md).</summary>
internal static class PortalPaths
{
    public const string Root = "portail";

    public static void EnsureName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".."
            || name.Any(c => c is '/' or '\\' || char.IsControl(c)))
        {
            throw new ArgumentException("Nom de fichier ou de dossier refusé.", nameof(name));
        }
    }

    public static void EnsureDirectory(string directory)
    {
        var segments = directory.Split('/');
        foreach (var segment in segments)
        {
            EnsureName(segment);
        }

        if (segments[0] != Root)
        {
            throw new ArgumentException($"Écriture autorisée sous « {Root} » seulement.", nameof(directory));
        }
    }
}
