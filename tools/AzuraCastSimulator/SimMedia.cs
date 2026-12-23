namespace AzuraCastSimulator;

/// <summary>Son de la bibliothèque simulée. Aucun contenu audio n'est conservé.</summary>
public sealed record SimMedia(int Id, string UniqueId, string Path, double Length, string Title, string Artist);
