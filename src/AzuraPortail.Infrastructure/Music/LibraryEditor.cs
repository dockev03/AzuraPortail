using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Music;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Music;

/// <summary>Fiche complète d'un titre, telle que saisie.</summary>
public sealed record TrackSheet(
    string Title,
    string Artist,
    string Album,
    string Genre,
    string Isrc,
    string? Label,
    string? Composer,
    string? Language,
    int? Bpm,
    int? Energy,
    Guid? CategoryId,
    IReadOnlyList<string> Tags);

/// <summary>
/// Changement commun à plusieurs titres. Nul : inchangé. Pour effacer : texte vide, 0 pour le tempo et
/// l'énergie, identifiant vide pour la catégorie.
/// </summary>
public sealed record TrackChanges(
    string? Artist = null,
    string? Album = null,
    string? Genre = null,
    string? Label = null,
    string? Composer = null,
    string? Language = null,
    int? Bpm = null,
    int? Energy = null,
    Guid? CategoryId = null,
    IReadOnlyList<string>? AddTags = null,
    IReadOnlyList<string>? RemoveTags = null)
{
    /// <summary>Ces champs réécrivent les fichiers dans AzuraCast.</summary>
    public bool WritesFiles => Artist is not null || Album is not null || Genre is not null;
}

public static class LibraryErrors
{
    public const string Invalid = "track_invalid";
    public const string Changed = "track_changed";
    public const string Retired = "track_retired";
    public const string NotFound = "not_found";
    public const string TooMany = "bulk_too_large";
    public const string UnknownCategory = "category_unknown";
    public const string InvalidCues = "cues_invalid";
    public const string CuesNotApplied = "cues_not_applied";

    /// <summary>AutoCue actif : le volume du titre doit être mesuré avant d'écrire un repère.</summary>
    public const string SoundPending = "sound_pending";
    public const string SoundUnreadable = "sound_unreadable";
}

public sealed record TrackFailure(Guid Id, string Label, string Code);

public sealed record BulkResult(string? Error, int Updated, IReadOnlyList<TrackFailure> Failures);

/// <summary>
/// Modifications du programmateur musical. Les tags d'AzuraCast (titre, artiste, album, genre, ISRC) y sont
/// écrits d'abord : s'il refuse ou ne répond pas, la copie ne change pas.
/// </summary>
public sealed class LibraryEditor(PortalDbContext db, IAzuraCastClient azuraCast, AuditLog audit)
{
    public const int MaxBulk = 500;

    public const int MaxBulkFiles = 100;

    /// <param name="seenAt">Dernière modification vue par la personne : on n'écrase pas plus récent.</param>
    public async Task<string?> UpdateAsync(
        Guid stationId, Guid id, TrackSheet sheet, DateTimeOffset seenAt, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LibraryLock.TakeAsync(db, cancellationToken);
        var track = await db.Tracks
            .SingleOrDefaultAsync(t => t.StationId == stationId && t.Id == id, cancellationToken);
        if (track is null)
        {
            return LibraryErrors.NotFound;
        }

        // La base garde la microseconde.
        if (Math.Abs((track.UpdatedAt - seenAt).Ticks) >= TimeSpan.TicksPerMillisecond)
        {
            return LibraryErrors.Changed;
        }

        var next = Clean(sheet, track);
        if (next is null)
        {
            return LibraryErrors.Invalid;
        }

        if (next.CategoryId is { } category && category != track.CategoryId
            && !await CategoryExistsAsync(stationId, category, cancellationToken))
        {
            return LibraryErrors.UnknownCategory;
        }

        var error = await ApplyAsync(stationId, track, next, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    public async Task<BulkResult> BulkAsync(
        Guid stationId, IReadOnlyList<Guid> ids, TrackChanges changes, CancellationToken cancellationToken)
    {
        var wanted = ids.Distinct().ToList();
        if (wanted.Count == 0)
        {
            return new(LibraryErrors.Invalid, 0, []);
        }

        if (wanted.Count > (changes.WritesFiles ? MaxBulkFiles : MaxBulk))
        {
            return new(LibraryErrors.TooMany, 0, []);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LibraryLock.TakeAsync(db, cancellationToken);
        if (changes.CategoryId is { } category && category != Guid.Empty
            && !await CategoryExistsAsync(stationId, category, cancellationToken))
        {
            return new(LibraryErrors.UnknownCategory, 0, []);
        }

        var tracks = await db.Tracks
            .Where(t => t.StationId == stationId && wanted.Contains(t.Id))
            .OrderBy(t => t.SearchText)
            .ToListAsync(cancellationToken);
        var sheets = tracks.Select(t => (Track: t, Sheet: Clean(Merge(t, changes), t))).ToList();
        if (sheets.Any(s => s.Sheet is null))
        {
            return new(LibraryErrors.Invalid, 0, []);
        }

        var failures = new List<TrackFailure>();
        var updated = 0;
        string? down = null;
        foreach (var (track, sheet) in sheets)
        {
            // AzuraCast muet : inutile d'attendre autant de délais qu'il reste de titres.
            var error = down is not null && Tags(track, sheet!).Count > 0
                ? down
                : await ApplyAsync(stationId, track, sheet!, cancellationToken);
            if (error is null)
            {
                updated++;
                continue;
            }

            failures.Add(new(track.Id, LibraryText.Label(track), error));
            if (error is AzuraCastErrors.Unreachable or AzuraCastErrors.Timeout or AzuraCastErrors.Unauthorized
                or AzuraCastErrors.NotConfigured)
            {
                down = error;
            }
        }

        // Ce qui est déjà écrit dans AzuraCast est enregistré, même si la demande est abandonnée.
        await db.SaveChangesAsync(CancellationToken.None);
        await transaction.CommitAsync(CancellationToken.None);
        return new(null, updated, failures);
    }

    private Task<bool> CategoryExistsAsync(Guid stationId, Guid id, CancellationToken cancellationToken) =>
        db.MusicCategories.AnyAsync(c => c.StationId == stationId && c.Id == id, cancellationToken);

    private async Task<string?> ApplyAsync(
        Guid stationId, Track track, TrackSheet next, CancellationToken cancellationToken)
    {
        var tags = Tags(track, next);
        if (tags.Count > 0)
        {
            if (track.RetiredAt is not null || track.MissingSince is not null)
            {
                return LibraryErrors.Retired;
            }

            try
            {
                await azuraCast.UpdateTagsAsync(track.AzuraCastId, tags, cancellationToken);
            }
            catch (AzuraCastException exception)
            {
                return exception.Code;
            }
        }

        var before = View(track);
        foreach (var (field, changed) in new[]
        {
            ("label", track.Label != next.Label),
            ("composer", track.Composer != next.Composer),
            ("language", track.Language != next.Language),
            ("bpm", track.Bpm != next.Bpm),
        })
        {
            if (changed && !track.EditedFields.Contains(field))
            {
                track.EditedFields = [.. track.EditedFields, field];
            }
        }

        (track.Title, track.Artist, track.Album, track.Genre, track.Isrc) =
            (next.Title, next.Artist, next.Album, next.Genre, next.Isrc);
        (track.Label, track.Composer, track.Language, track.Bpm, track.Energy, track.CategoryId) =
            (next.Label, next.Composer, next.Language, next.Bpm, next.Energy, next.CategoryId);
        if (!track.Tags.SequenceEqual(next.Tags, StringComparer.Ordinal))
        {
            track.Tags = [.. next.Tags];
        }

        track.SearchText = LibraryText.Search(track);

        var after = View(track);
        var changedKeys = after.Keys.Where(key => !Equals(before[key], after[key])).ToList();
        if (changedKeys.Count > 0)
        {
            audit.Add(
                stationId, AuditActions.TrackUpdated, "track", track.Id, LibraryText.Label(track),
                changedKeys.ToDictionary(key => key, key => before[key]),
                changedKeys.ToDictionary(key => key, key => after[key]));
        }

        return null;
    }

    private static Dictionary<string, object?> View(Track track) => new()
    {
        ["title"] = track.Title,
        ["artist"] = track.Artist,
        ["album"] = track.Album,
        ["genre"] = track.Genre,
        ["isrc"] = track.Isrc,
        ["label"] = track.Label,
        ["composer"] = track.Composer,
        ["language"] = track.Language,
        ["bpm"] = track.Bpm,
        ["energy"] = track.Energy,
        ["categoryId"] = track.CategoryId,
        ["tags"] = string.Join(", ", track.Tags),
    };

    /// <summary>Ce qu'il faut écrire dans AzuraCast : les seuls tags qui changent.</summary>
    private static Dictionary<string, string> Tags(Track track, TrackSheet next)
    {
        var tags = new Dictionary<string, string>();
        foreach (var (name, before, after) in new[]
        {
            ("title", track.Title, next.Title),
            ("artist", track.Artist, next.Artist),
            ("album", track.Album, next.Album),
            ("genre", track.Genre, next.Genre),
            ("isrc", track.Isrc, next.Isrc),
        })
        {
            if (before != after)
            {
                tags[name] = after;
            }
        }

        return tags;
    }

    private static TrackSheet Merge(Track track, TrackChanges changes)
    {
        var removed = (changes.RemoveTags ?? []).Select(MusicRules.Words).ToHashSet(StringComparer.Ordinal);
        return new(
            track.Title,
            changes.Artist ?? track.Artist,
            changes.Album ?? track.Album,
            changes.Genre ?? track.Genre,
            track.Isrc,
            changes.Label ?? track.Label,
            changes.Composer ?? track.Composer,
            changes.Language ?? track.Language,
            changes.Bpm is { } bpm ? (bpm == 0 ? null : bpm) : track.Bpm,
            changes.Energy is { } energy ? (energy == 0 ? null : energy) : track.Energy,
            changes.CategoryId is { } category ? (category == Guid.Empty ? null : category) : track.CategoryId,
            [.. track.Tags.Where(t => !removed.Contains(MusicRules.Words(t))), .. changes.AddTags ?? []]);
    }

    /// <summary>
    /// Saisie nettoyée et contrôlée, nulle si refusée. Seul ce qui change est contrôlé : un tag déjà hors
    /// norme dans le fichier n'empêche pas de compléter le titre.
    /// </summary>
    private static TrackSheet? Clean(TrackSheet sheet, Track current)
    {
        static string Trim(string? value) => (value ?? string.Empty).Trim();
        static string? Optional(string? value) => Trim(value) is { Length: > 0 } text ? text : null;
        static bool Fits(string value, string before, int max) =>
            value == before || (value.Length <= max && !value.Any(char.IsControl));

        var title = Trim(sheet.Title);
        var artist = Trim(sheet.Artist);
        var album = Trim(sheet.Album);
        var genre = Trim(sheet.Genre);
        var isrc = Trim(sheet.Isrc);
        var label = Optional(sheet.Label);
        var composer = Optional(sheet.Composer);
        var language = Optional(sheet.Language);
        var tags = MusicRules.CleanTags(sheet.Tags ?? []);

        if (isrc != current.Isrc && isrc.Length > 0)
        {
            if (MusicRules.NormalizeIsrc(isrc) is not { } normalized)
            {
                return null;
            }

            isrc = normalized;
        }

        if (language is not null)
        {
            language = MusicRules.NormalizeLanguage(language);
            if (language is null)
            {
                return null;
            }
        }

        var valid = (title == current.Title || title.Length > 0)
            && Fits(title, current.Title, MusicRules.MaxTextLength)
            && Fits(artist, current.Artist, MusicRules.MaxTextLength)
            && Fits(album, current.Album, MusicRules.MaxAlbumLength)
            && Fits(genre, current.Genre, MusicRules.MaxTextLength)
            && Fits(label ?? string.Empty, current.Label ?? string.Empty, MusicRules.MaxCreditLength)
            && Fits(composer ?? string.Empty, current.Composer ?? string.Empty, MusicRules.MaxCreditLength)
            && sheet.Bpm is null or (>= MusicRules.MinBpm and <= MusicRules.MaxBpm)
            && sheet.Energy is null or (>= MusicRules.MinEnergy and <= MusicRules.MaxEnergy)
            && tags.Count <= MusicRules.MaxTags
            && tags.All(t => t.Length <= MusicRules.MaxTagLength && !t.Any(char.IsControl));

        return valid
            ? new(title, artist, album, genre, isrc, label, composer, language, sheet.Bpm, sheet.Energy,
                sheet.CategoryId, tags)
            : null;
    }
}
