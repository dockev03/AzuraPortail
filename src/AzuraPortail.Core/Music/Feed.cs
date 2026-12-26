namespace AzuraPortail.Core.Music;

/// <summary>Playlist alimentée par une catégorie.</summary>
public sealed record FeedTarget(int PlaylistId, Guid CategoryId);

/// <summary>Ce qui change sur un fichier : playlists à ajouter et à retirer.</summary>
public sealed record FeedChange(IReadOnlyList<int> Add, IReadOnlyList<int> Remove)
{
    public bool IsEmpty => Add.Count == 0 && Remove.Count == 0;

    /// <summary>
    /// La catégorie dicte le contenu : le titre entre dans sa playlist et en sort quand il la quitte. Un
    /// rattachement par dossier n'est ni retiré ni doublé.
    /// </summary>
    /// <param name="category">Catégorie du titre, nulle s'il n'en a pas.</param>
    /// <param name="direct">Playlists du fichier, ajoutées une à une.</param>
    /// <param name="folder">Playlists qu'il tient d'un dossier.</param>
    public static FeedChange For(
        Guid? category,
        IReadOnlyCollection<int> direct,
        IReadOnlyCollection<int> folder,
        IReadOnlyList<FeedTarget> targets) => new(
        [.. targets
            .Where(t => t.CategoryId == category && !direct.Contains(t.PlaylistId) && !folder.Contains(t.PlaylistId))
            .Select(t => t.PlaylistId)],
        [.. targets
            .Where(t => t.CategoryId != category && direct.Contains(t.PlaylistId))
            .Select(t => t.PlaylistId)]);
}
