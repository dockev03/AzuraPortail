using AzuraPortail.Core.Music;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AzuraPortail.Infrastructure.Music;

/// <summary>
/// Tient le contenu des playlists alimentées par une catégorie. Chaque fichier est relu juste avant d'être
/// écrit, et seuls les titres connus de la bibliothèque sont touchés.
/// </summary>
public sealed partial class PlaylistFeed(
    PortalDbContext db,
    IAzuraCastClient azuraCast,
    JobQueue queue,
    TimeProvider timeProvider,
    ILogger<PlaylistFeed> logger) : IJobHandler
{
    public const string Type = "playlist.feed";

    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

    /// <summary>Fichiers écrits par passage : le reste part aussitôt après, sans garder le verrou.</summary>
    public const int BatchSize = 200;

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        if (await db.FirstStationIdAsync(cancellationToken) is not { } stationId)
        {
            return;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LibraryLock.TakeAsync(db, cancellationToken);
        var fed = await db.Playlists
            .Where(p => p.StationId == stationId && p.Attached && p.CategoryId != null)
            .ToListAsync(cancellationToken);
        if (fed.Count == 0)
        {
            return;
        }

        var more = false;
        try
        {
            more = await ApplyAsync(stationId, fed, cancellationToken);
        }
        catch (AzuraCastException exception)
        {
            LogFailed(exception.Code);
            foreach (var playlist in fed)
            {
                playlist.FeedError = exception.Code;
            }
        }

        // Ce qui est déjà écrit dans AzuraCast est enregistré.
        await db.SaveChangesAsync(CancellationToken.None);
        await transaction.CommitAsync(CancellationToken.None);
        if (more)
        {
            await queue.EnqueueAsync(
                Type,
                new { },
                stationId,
                dedupKey: FormattableString.Invariant(
                    $"{Type}:next:{timeProvider.GetUtcNow().ToUnixTimeMilliseconds()}"),
                cancellationToken: cancellationToken);
        }
    }

    /// <summary>Catégorie de chaque titre présent, par identifiant de fichier AzuraCast.</summary>
    internal static async Task<Dictionary<string, Guid?>> CategoriesAsync(
        PortalDbContext db, Guid stationId, CancellationToken cancellationToken) =>
        await db.Tracks.AsNoTracking()
            .Where(t => t.StationId == stationId && t.RetiredAt == null)
            .ToDictionaryAsync(t => t.MediaRef, t => t.CategoryId, StringComparer.Ordinal, cancellationToken);

    /// <returns>Vrai s'il reste des fichiers à écrire.</returns>
    private async Task<bool> ApplyAsync(Guid stationId, List<Playlist> fed, CancellationToken cancellationToken)
    {
        var remote = await azuraCast.GetPlaylistsAsync(cancellationToken);
        var existing = remote.Select(p => p.Id).ToHashSet();
        var categories = await CategoriesAsync(db, stationId, cancellationToken);
        var targets = new List<FeedTarget>();
        foreach (var playlist in fed)
        {
            var category = playlist.CategoryId!.Value;
            playlist.FeedError =
                remote.FirstOrDefault(p => p.Id == playlist.AzuraCastId) is not { Source: Playlist.SongsSource }
                    ? PlaylistErrors.NotSongs
                    // Jamais de vidage d'office : une catégorie vide est plus souvent un oubli.
                    : !categories.Values.Contains(category) ? PlaylistErrors.CategoryEmpty : null;
            if (playlist.FeedError is null)
            {
                targets.Add(new(playlist.AzuraCastId, category));
            }
        }

        if (targets.Count == 0)
        {
            return false;
        }

        var files = await azuraCast.GetFilesAsync(cancellationToken);
        var pending = files
            .Where(f => categories.TryGetValue(f.UniqueId, out var category)
                && !FeedChange.For(category, f.DirectPlaylists, f.FolderPlaylists, targets).IsEmpty)
            .ToList();
        var tracks = await db.Tracks
            .Where(t => t.StationId == stationId && t.RetiredAt == null)
            .ToDictionaryAsync(t => t.MediaRef, StringComparer.Ordinal, cancellationToken);
        foreach (var listed in pending.Take(BatchSize))
        {
            var file = await azuraCast.GetFileAsync(listed.Id, cancellationToken);
            var change = FeedChange.For(
                categories[listed.UniqueId], file.DirectPlaylists, file.FolderPlaylists, targets);
            if (change.IsEmpty)
            {
                continue;
            }

            List<int> next =
                [.. file.DirectPlaylists.Except(change.Remove).Union(change.Add).Where(existing.Contains).Order()];
            await azuraCast.SetFilePlaylistsAsync(file.Id, next, cancellationToken);
            tracks[listed.UniqueId].PlaylistIds = next;
        }

        var now = timeProvider.GetUtcNow();
        foreach (var playlist in fed.Where(p => p.FeedError is null))
        {
            playlist.FedAt = now;
        }

        return pending.Count > BatchSize;
    }

    [LoggerMessage(LogLevel.Warning, "Alimentation des playlists impossible : {Code}.")]
    private partial void LogFailed(string code);
}
