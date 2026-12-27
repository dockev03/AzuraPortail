using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Music;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Music;

/// <summary>Réglages qu'on peut changer depuis le portail.</summary>
public sealed record PlaylistSettings(string Name, int Weight, bool Enabled);

/// <summary>Effet d'une alimentation par catégorie, avant de l'activer.</summary>
public sealed record FeedPreview(int Added, int Removed, int KeptByFolder, int CategoryTracks);

public static class PlaylistErrors
{
    public const string Invalid = "playlist_invalid";
    public const string NameTaken = "playlist_name_taken";
    public const string Changed = "playlist_changed";
    public const string NotAttached = "playlist_not_attached";
    public const string NotSongs = "playlist_not_songs";
    public const string CategoryUsed = "playlist_category_used";
    public const string CategoryEmpty = "playlist_category_empty";
    public const string NotFound = "not_found";
}

public sealed record PlaylistResult(string? Error, Guid Id = default);

/// <summary>
/// Pilotage des playlists (MUS-02). AzuraCast fait foi : il est relu avant d'écrire, et la copie ne change que
/// s'il accepte. Seule une playlist rattachée est modifiée.
/// </summary>
public sealed class PlaylistEditor(
    PortalDbContext db,
    IAzuraCastClient azuraCast,
    AuditLog audit,
    JobQueue queue,
    TimeProvider timeProvider)
{
    public async Task<PlaylistResult> CreateAsync(
        Guid stationId, string? name, int weight, CancellationToken cancellationToken)
    {
        if (Name(name) is not { } wanted || weight is < Playlist.MinWeight or > Playlist.MaxWeight)
        {
            return new(PlaylistErrors.Invalid);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LibraryLock.TakeAsync(db, cancellationToken);
        try
        {
            var remote = await azuraCast.GetPlaylistsAsync(cancellationToken);
            if (remote.Any(p => string.Equals(p.Name, wanted, StringComparison.OrdinalIgnoreCase)))
            {
                return new(PlaylistErrors.NameTaken);
            }

            var playlist = PlaylistCopy.New(
                stationId, await azuraCast.CreatePlaylistAsync(wanted, weight, cancellationToken));
            playlist.Attached = true;
            db.Playlists.Add(playlist);
            audit.Add(stationId, AuditActions.PlaylistCreated, "playlist", playlist.Id, playlist.Name,
                after: new { playlist.Name, playlist.Weight });

            // Créée dans AzuraCast : on l'enregistre même si la demande est abandonnée.
            await db.SaveChangesAsync(CancellationToken.None);
            await transaction.CommitAsync(CancellationToken.None);
            return new(null, playlist.Id);
        }
        catch (AzuraCastException exception)
        {
            return new(exception.Code);
        }
    }

    /// <param name="seen">Réglages vus par la personne : un changement fait entre-temps n'est pas écrasé.</param>
    public async Task<string?> UpdateAsync(
        Guid stationId, Guid id, PlaylistSettings next, PlaylistSettings seen, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LibraryLock.TakeAsync(db, cancellationToken);
        if (await FindAsync(stationId, id, cancellationToken) is not { } playlist)
        {
            return PlaylistErrors.NotFound;
        }

        if (!playlist.Attached)
        {
            return PlaylistErrors.NotAttached;
        }

        // Un réglage inchangé n'est pas contrôlé : AzuraCast accepte des poids hors bornes.
        var name = next.Name == seen.Name ? seen.Name : Name(next.Name);
        if (name is null
            || (next.Weight != seen.Weight && next.Weight is < Playlist.MinWeight or > Playlist.MaxWeight))
        {
            return PlaylistErrors.Invalid;
        }

        try
        {
            var all = await azuraCast.GetPlaylistsAsync(cancellationToken);
            if (all.FirstOrDefault(p => p.Id == playlist.AzuraCastId) is not { } remote)
            {
                return PlaylistErrors.NotFound;
            }

            if (new PlaylistSettings(remote.Name, remote.Weight, remote.IsEnabled) != seen)
            {
                return PlaylistErrors.Changed;
            }

            var changes = new Dictionary<string, object>();
            var before = new Dictionary<string, object>();
            if (name != remote.Name)
            {
                if (all.Any(p => p.Id != remote.Id && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
                {
                    return PlaylistErrors.NameTaken;
                }

                (before["name"], changes["name"]) = (remote.Name, name);
            }

            if (next.Weight != remote.Weight)
            {
                (before["weight"], changes["weight"]) = (remote.Weight, next.Weight);
            }

            if (next.Enabled != remote.IsEnabled)
            {
                (before["is_enabled"], changes["is_enabled"]) = (remote.IsEnabled, next.Enabled);
            }

            PlaylistCopy.Apply(playlist, remote);
            if (changes.Count > 0)
            {
                await azuraCast.UpdatePlaylistAsync(remote.Id, changes, cancellationToken);
                (playlist.Name, playlist.Weight, playlist.Enabled) = (name, next.Weight, next.Enabled);
                audit.Add(stationId, AuditActions.PlaylistUpdated, "playlist", playlist.Id, playlist.Name, before, changes);
            }
        }
        catch (AzuraCastException exception)
        {
            return exception.Code;
        }

        await db.SaveChangesAsync(CancellationToken.None);
        await transaction.CommitAsync(CancellationToken.None);
        return null;
    }

    /// <summary>Détacher arrête aussi l'alimentation ; le contenu reste en l'état.</summary>
    public async Task<string?> AttachAsync(
        Guid stationId, Guid id, bool attached, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LibraryLock.TakeAsync(db, cancellationToken);
        if (await FindAsync(stationId, id, cancellationToken) is not { } playlist)
        {
            return PlaylistErrors.NotFound;
        }

        if (playlist.Attached != attached)
        {
            playlist.Attached = attached;
            if (!attached)
            {
                (playlist.CategoryId, playlist.FeedError, playlist.FedAt) = (null, null, null);
            }

            audit.Add(stationId, attached ? AuditActions.PlaylistAttached : AuditActions.PlaylistDetached, "playlist", id, playlist.Name);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return null;
    }

    public async Task<string?> SetFeedAsync(
        Guid stationId, Guid id, Guid? categoryId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LibraryLock.TakeAsync(db, cancellationToken);
        var (playlist, error) = await CheckFeedAsync(stationId, id, categoryId, cancellationToken);
        if (playlist is null)
        {
            return error;
        }

        if (playlist.CategoryId != categoryId)
        {
            audit.Add(stationId, AuditActions.PlaylistFeedChanged, "playlist", id, playlist.Name,
                new { playlist.CategoryId }, new { CategoryId = categoryId });
            (playlist.CategoryId, playlist.FeedError, playlist.FedAt) = (categoryId, null, null);
            await db.SaveChangesAsync(cancellationToken);
        }

        if (categoryId is not null)
        {
            await queue.EnqueueAsync(
                PlaylistFeed.Type,
                new { },
                stationId,
                dedupKey: FormattableString.Invariant(
                    $"{PlaylistFeed.Type}:{id}:{timeProvider.GetUtcNow().ToUnixTimeMilliseconds()}"),
                cancellationToken: cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    public async Task<(FeedPreview? Preview, string? Error)> PreviewFeedAsync(
        Guid stationId, Guid id, Guid categoryId, CancellationToken cancellationToken)
    {
        var (playlist, error) = await CheckFeedAsync(stationId, id, categoryId, cancellationToken);
        if (playlist is null)
        {
            return (null, error);
        }

        try
        {
            var files = await azuraCast.GetFilesAsync(cancellationToken);
            var categories = await PlaylistFeed.CategoriesAsync(db, stationId, cancellationToken);
            var targets = new List<FeedTarget> { new(playlist.AzuraCastId, categoryId) };
            int added = 0, removed = 0, kept = 0;
            foreach (var file in files)
            {
                if (!categories.TryGetValue(file.UniqueId, out var category))
                {
                    continue;
                }

                var change = FeedChange.For(category, file.DirectPlaylists, file.FolderPlaylists, targets);
                added += change.Add.Count;
                removed += change.Remove.Count;
                kept += category != categoryId && file.FolderPlaylists.Contains(playlist.AzuraCastId) ? 1 : 0;
            }

            return (new(added, removed, kept, categories.Values.Count(c => c == categoryId)), null);
        }
        catch (AzuraCastException exception)
        {
            return (null, exception.Code);
        }
    }

    private async Task<(Playlist? Playlist, string? Error)> CheckFeedAsync(
        Guid stationId, Guid id, Guid? categoryId, CancellationToken cancellationToken)
    {
        if (await FindAsync(stationId, id, cancellationToken) is not { } playlist)
        {
            return (null, PlaylistErrors.NotFound);
        }

        if (!playlist.Attached)
        {
            return (null, PlaylistErrors.NotAttached);
        }

        if (categoryId is not { } category)
        {
            return (playlist, null);
        }

        if (!playlist.CanBeFed)
        {
            return (null, PlaylistErrors.NotSongs);
        }

        if (!await db.MusicCategories.AnyAsync(c => c.StationId == stationId && c.Id == category, cancellationToken))
        {
            return (null, LibraryErrors.UnknownCategory);
        }

        return await db.Playlists.AnyAsync(
            p => p.StationId == stationId && p.Id != id && p.CategoryId == category, cancellationToken)
            ? (null, PlaylistErrors.CategoryUsed)
            : (playlist, null);
    }

    private Task<Playlist?> FindAsync(Guid stationId, Guid id, CancellationToken cancellationToken) =>
        db.Playlists.SingleOrDefaultAsync(p => p.StationId == stationId && p.Id == id, cancellationToken);

    private static string? Name(string? value) =>
        value?.Trim() is { Length: > 0 and <= Playlist.MaxNameLength } name && !name.Any(char.IsControl)
            ? name
            : null;
}
