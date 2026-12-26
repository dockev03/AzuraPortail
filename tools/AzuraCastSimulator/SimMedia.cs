namespace AzuraCastSimulator;

/// <summary>Son de la bibliothèque simulée. Aucun contenu audio n'est conservé.</summary>
public sealed record SimMedia(int Id, string UniqueId, string Path, double Length, string Title, string Artist)
{
    public string Album { get; init; } = "";

    public string Genre { get; init; } = "";

    public string? Isrc { get; init; }

    public long Size => (long)(Length * 16_000);

    /// <summary>Champs personnalisés d'AzuraCast, par nom court. Nul : aucun.</summary>
    public IReadOnlyDictionary<string, string?>? CustomFields { get; init; }
}
