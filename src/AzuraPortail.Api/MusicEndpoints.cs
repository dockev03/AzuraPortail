using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Music;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Music;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Api;

/// <summary>Bibliothèque musicale (MUS-01).</summary>
public static class MusicEndpoints
{
    public const int PageSize = 100;

    /// <summary>Valeur du filtre de langue pour les titres sans langue.</summary>
    public const string UnknownLanguage = "unknown";

    public sealed record TrackView(
        Guid Id,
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
        IReadOnlyList<string> Tags,
        string Path,
        int LengthMs,
        DateTimeOffset? RetiredAt,
        DateTimeOffset UpdatedAt,
        bool IsDuplicate);

    public sealed record SyncView(DateTimeOffset? LastSuccessAt, string? Error);

    public sealed record Counts(int Active, int UnknownLanguage, int Duplicates, int Retired);

    public sealed record ListView(
        IReadOnlyList<TrackView> Items,
        int Total,
        int PageSize,
        Counts Counts,
        IReadOnlyList<string> Languages,
        IReadOnlyList<string> Tags,
        SyncView Sync,
        bool CanWrite);

    public sealed record DuplicateView(Guid Id, string Title, string Artist, string Path, int LengthMs);

    public sealed record TrackDetail(
        TrackView Track,
        IReadOnlyList<DuplicateView> Duplicates,
        int Plays,
        DateTimeOffset? LastPlayedAt);

    public sealed record UpdateRequest(TrackSheet Sheet, DateTimeOffset UpdatedAt);

    public sealed record CuesRequest(CuePoints Points, CuePoints Seen);

    public sealed record BulkRequest(Guid[] Ids, TrackChanges Changes);

    public sealed record CategoryView(Guid Id, string Name, int Tracks, bool ExcludedFromQuota, int? TitleRestMinutes);

    public sealed record CategoryQuotaRequest(bool Excluded);

    public sealed record CategoryRequest(string Name);

    public static void MapMusic(this IEndpointRouteBuilder routes)
    {
        var music = routes.MapGroup("/api/music");
        MapTracks(music);
        MapCues(music.MapGroup("/tracks/{id:guid}"));
        MapCategories(music.MapGroup("/categories"));

        music.MapPost("/sync", async (
            PortalDbContext db,
            JobQueue queue,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            if (await db.FirstStationIdAsync(cancellationToken) is not { } stationId)
            {
                return NotFound();
            }

            // Une demande par minute suffit.
            var minute = timeProvider.GetUtcNow().ToUnixTimeSeconds() / 60;
            await queue.EnqueueAsync(
                LibrarySync.Type,
                new { },
                stationId,
                dedupKey: FormattableString.Invariant($"{LibrarySync.Type}:manual:{minute}"),
                maxAttempts: 1,
                cancellationToken: cancellationToken);
            return Results.Accepted();
        }).RequireAccess(PortalAction.MusicLibrary, AccessLevel.Write);
    }

    private static void MapTracks(RouteGroupBuilder music)
    {
        music.MapGet("/tracks", async (
            HttpContext context,
            PortalDbContext db,
            TimeProvider timeProvider,
            CancellationToken cancellationToken,
            string? q = null,
            Guid? category = null,
            string? language = null,
            string? tag = null,
            string status = "active",
            int page = 1) =>
        {
            var signatures = await SignaturesAsync(db, cancellationToken);
            var duplicates = Duplicates.Find(signatures);

            var all = db.Tracks.AsNoTracking();
            var active = all.Where(t => t.RetiredAt == null);
            var tracks = status switch
            {
                "retired" => all.Where(t => t.RetiredAt != null),
                "duplicates" => active.Where(t => duplicates.Keys.Contains(t.Id)),
                _ => active,
            };
            foreach (var word in MusicRules.Words(q).Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                tracks = tracks.Where(t => t.SearchText.Contains(word));
            }

            if (category is { } wanted)
            {
                tracks = wanted == Guid.Empty
                    ? tracks.Where(t => t.CategoryId == null)
                    : tracks.Where(t => t.CategoryId == wanted);
            }

            if (!string.IsNullOrEmpty(language))
            {
                tracks = language == UnknownLanguage
                    ? tracks.Where(t => t.Language == null)
                    : tracks.Where(t => t.Language == language);
            }

            if (!string.IsNullOrEmpty(tag))
            {
                tracks = tracks.Where(t => t.Tags.Contains(tag));
            }

            var total = await tracks.CountAsync(cancellationToken);
            var items = await tracks
                .OrderBy(t => t.SearchText).ThenBy(t => t.Id)
                .Skip((Math.Clamp(page, 1, 10_000) - 1) * PageSize)
                .Take(PageSize)
                .ToListAsync(cancellationToken);
            var counts = new Counts(
                await active.CountAsync(cancellationToken),
                await active.CountAsync(t => t.Language == null, cancellationToken),
                duplicates.Count,
                await all.CountAsync(t => t.RetiredAt != null, cancellationToken));
            var languages = await all.Where(t => t.Language != null).Select(t => t.Language!).Distinct().Order()
                .ToListAsync(cancellationToken);
            var tags = await all.SelectMany(t => t.Tags).Distinct().Order().ToListAsync(cancellationToken);
            var state = await db.LibraryStates.AsNoTracking().FirstOrDefaultAsync(cancellationToken);

            return Results.Ok(new ListView(
                [.. items.Select(t => View(t, duplicates.ContainsKey(t.Id)))],
                total,
                PageSize,
                counts,
                languages,
                tags,
                new(await LocalAsync(db, timeProvider, state?.LastSuccessAt, cancellationToken), state?.Error),
                CanWrite(context)));
        }).RequireReadSomewhere(PortalAction.MusicLibrary);

        music.MapGet("/tracks/{id:guid}", async (
            Guid id,
            PortalDbContext db,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            if (await db.Tracks.AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, cancellationToken)
                is not { } track)
            {
                return NotFound();
            }

            var others = Duplicates.Find(await SignaturesAsync(db, cancellationToken))
                .GetValueOrDefault(id) ?? [];
            var duplicates = await db.Tracks.AsNoTracking()
                .Where(t => others.Contains(t.Id))
                .OrderBy(t => t.SearchText)
                .Select(t => new DuplicateView(t.Id, t.Title, t.Artist, t.Path, t.LengthMs))
                .ToListAsync(cancellationToken);

            // Le journal des passages garde l'identifiant joué : tous ceux que le titre a portés comptent.
            var plays = db.Plays.Where(p => p.StationId == track.StationId && db.TrackMedia.Any(m =>
                m.TrackId == id && m.StationId == p.StationId && m.MediaRef == p.MediaRef));

            return Results.Ok(new TrackDetail(
                View(track, duplicates.Count > 0),
                duplicates,
                await plays.CountAsync(cancellationToken),
                await LocalAsync(
                    db,
                    timeProvider,
                    await plays.MaxAsync(p => (DateTimeOffset?)p.StartedAt, cancellationToken),
                    cancellationToken)));
        }).RequireReadSomewhere(PortalAction.MusicLibrary);

        music.MapPut("/tracks/{id:guid}", async (
            Guid id,
            UpdateRequest request,
            PortalDbContext db,
            LibraryEditor editor,
            CancellationToken cancellationToken) =>
        {
            if (request.Sheet is null || await db.FirstStationIdAsync(cancellationToken) is not { } stationId)
            {
                return ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest);
            }

            var error = await editor.UpdateAsync(
                stationId, id, request.Sheet, request.UpdatedAt, cancellationToken);
            return error is null ? Results.NoContent() : ApiErrors.Problem(StatusOf(error), error);
        }).RequireAccess(PortalAction.MusicLibrary, AccessLevel.Write);

        music.MapPost("/tracks/bulk", async (
            BulkRequest request,
            PortalDbContext db,
            LibraryEditor editor,
            CancellationToken cancellationToken) =>
        {
            if (request.Ids is null || request.Changes is null
                || await db.FirstStationIdAsync(cancellationToken) is not { } stationId)
            {
                return ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest);
            }

            var result = await editor.BulkAsync(stationId, request.Ids, request.Changes, cancellationToken);
            return result.Error is null
                ? Results.Ok(new { result.Updated, result.Failures })
                : ApiErrors.Problem(StatusOf(result.Error), result.Error);
        }).RequireAccess(PortalAction.MusicLibrary, AccessLevel.Write);
    }

    /// <summary>Points de repère (MUS-06). Lire et écouter suit la bibliothèque ; écrire exige toute la station.</summary>
    private static void MapCues(RouteGroupBuilder track)
    {
        track.MapGet("/cues", async (Guid id, CueEditor editor, CancellationToken cancellationToken) =>
            await editor.ReadAsync(id, cancellationToken) is { } sheet
                ? Results.Ok(new
                {
                    sheet.Points,
                    sheet.LengthMs,
                    sheet.AmplifyDb,
                    sheet.GainDb,
                    sheet.AutoCue,
                    sheet.Queued,
                    Sound = sheet.Sound switch
                    {
                        LibrarySoundStatus.Ready => "ready",
                        LibrarySoundStatus.Preparing => "preparing",
                        _ => "unreadable",
                    },
                    sheet.Error,
                })
                : NotFound()).RequireReadSomewhere(PortalAction.MusicLibrary);

        track.MapPut("/cues", async (
            Guid id, CuesRequest request, PortalDbContext db, CueEditor editor, CancellationToken cancellationToken) =>
        {
            if (request.Points is null || request.Seen is null
                || await db.FirstStationIdAsync(cancellationToken) is not { } stationId)
            {
                return ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest);
            }

            var error = await editor.SaveAsync(stationId, id, request.Points, request.Seen, cancellationToken);
            return error is null ? Results.NoContent() : ApiErrors.Problem(StatusOf(error), error);
        }).RequireAccess(PortalAction.MusicLibrary, AccessLevel.Write);

        // 202 : le worker prépare le son, l'écran redemande.
        track.MapGet("/peaks", (Guid id, HttpContext context, PortalDbContext db, LibrarySounds sounds,
            CancellationToken cancellationToken) =>
            SoundAsync(id, context, db, sounds, "application/octet-stream", sounds.PeaksPath, cancellationToken))
            .RequireReadSomewhere(PortalAction.MusicLibrary);

        track.MapGet("/preview", (Guid id, HttpContext context, PortalDbContext db, LibrarySounds sounds,
            CancellationToken cancellationToken) =>
            SoundAsync(id, context, db, sounds, "audio/mpeg", sounds.PreviewPath, cancellationToken))
            .RequireReadSomewhere(PortalAction.MusicLibrary);
    }

    private static async Task<IResult> SoundAsync(
        Guid id,
        HttpContext context,
        PortalDbContext db,
        LibrarySounds sounds,
        string contentType,
        Func<Track, string> pathOf,
        CancellationToken cancellationToken)
    {
        if (await db.Tracks.AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, cancellationToken)
            is not { RetiredAt: null, MissingSince: null } track)
        {
            return NotFound();
        }

        context.Response.Headers.CacheControl = "private, no-cache";
        context.Response.Headers.XContentTypeOptions = "nosniff";
        var state = await sounds.PrepareAsync(track, cancellationToken);
        return state.Status switch
        {
            LibrarySoundStatus.Preparing => Results.Accepted(),
            LibrarySoundStatus.Ready when File.Exists(pathOf(track)) =>
                Results.File(pathOf(track), contentType, enableRangeProcessing: true),
            _ => ApiErrors.Problem(StatusCodes.Status422UnprocessableEntity, LibraryErrors.SoundUnreadable),
        };
    }

    private static void MapCategories(RouteGroupBuilder categories)
    {
        categories.MapGet("", async (PortalDbContext db, CancellationToken cancellationToken) =>
            await db.MusicCategories.AsNoTracking()
                .OrderBy(c => c.Name)
                .Select(c => new CategoryView(
                    c.Id,
                    c.Name,
                    db.Tracks.Count(t => t.CategoryId == c.Id && t.RetiredAt == null),
                    c.ExcludedFromQuota,
                    c.TitleRestMinutes))
                .ToListAsync(cancellationToken))
            .RequireReadSomewhere(PortalAction.MusicLibrary);

        categories.MapPost("", async (
            CategoryRequest request,
            PortalDbContext db,
            AuditLog audit,
            CancellationToken cancellationToken) =>
        {
            if (await db.FirstStationIdAsync(cancellationToken) is not { } stationId
                || Name(request) is not { } name)
            {
                return ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest);
            }

            if (await TakenAsync(db, name, null, cancellationToken))
            {
                return ApiErrors.Problem(StatusCodes.Status409Conflict, CategoryTaken);
            }

            var category = new MusicCategory { StationId = stationId, Name = name };
            db.MusicCategories.Add(category);
            audit.Add(stationId, AuditActions.MusicCategoryCreated, "music_category", category.Id, name);
            await db.SaveChangesAsync(cancellationToken);
            return Results.Ok(new CategoryView(category.Id, name, 0, false, null));
        }).RequireAccess(PortalAction.MusicLibrary, AccessLevel.Write);

        categories.MapPut("/{id:guid}", async (
            Guid id,
            CategoryRequest request,
            PortalDbContext db,
            AuditLog audit,
            CancellationToken cancellationToken) =>
        {
            if (Name(request) is not { } name)
            {
                return ApiErrors.Problem(StatusCodes.Status400BadRequest, ApiErrors.InvalidRequest);
            }

            if (await db.MusicCategories.SingleOrDefaultAsync(c => c.Id == id, cancellationToken)
                is not { } category)
            {
                return NotFound();
            }

            if (await TakenAsync(db, name, id, cancellationToken))
            {
                return ApiErrors.Problem(StatusCodes.Status409Conflict, CategoryTaken);
            }

            audit.Add(category.StationId, AuditActions.MusicCategoryRenamed, "music_category", id, name,
                new { category.Name }, new { Name = name });
            category.Name = name;
            await db.SaveChangesAsync(cancellationToken);
            return Results.NoContent();
        }).RequireAccess(PortalAction.MusicLibrary, AccessLevel.Write);

        categories.MapPut("/{id:guid}/quota", async (
            Guid id,
            CategoryQuotaRequest request,
            PortalDbContext db,
            AuditLog audit,
            CancellationToken cancellationToken) =>
        {
            if (await db.MusicCategories.SingleOrDefaultAsync(c => c.Id == id, cancellationToken)
                is not { } category)
            {
                return NotFound();
            }

            audit.Add(category.StationId, AuditActions.MusicCategoryQuotaChanged, "music_category", id, category.Name,
                new { category.ExcludedFromQuota }, new { ExcludedFromQuota = request.Excluded });
            category.ExcludedFromQuota = request.Excluded;
            await db.SaveChangesAsync(cancellationToken);
            return Results.NoContent();
        }).RequireAccess(PortalAction.MusicLibrary, AccessLevel.Write);

        categories.MapDelete("/{id:guid}", async (
            Guid id,
            PortalDbContext db,
            AuditLog audit,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            if (await db.MusicCategories.SingleOrDefaultAsync(c => c.Id == id, cancellationToken)
                is not { } category)
            {
                return NotFound();
            }

            var now = timeProvider.GetUtcNow();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await db.Tracks.Where(t => t.CategoryId == id).ExecuteUpdateAsync(
                set => set.SetProperty(t => t.CategoryId, (Guid?)null).SetProperty(t => t.UpdatedAt, now),
                cancellationToken);
            // La playlist garde son contenu, mais plus rien ne la dicte.
            await db.Playlists.Where(p => p.CategoryId == id).ExecuteUpdateAsync(
                set => set.SetProperty(p => p.CategoryId, (Guid?)null).SetProperty(p => p.UpdatedAt, now),
                cancellationToken);
            // Emplacements d'heure type : sautés jusqu'au choix d'une autre catégorie.
            await db.Set<MusicClockSlot>().Where(s => s.CategoryId == id).ExecuteUpdateAsync(
                set => set.SetProperty(s => s.CategoryId, (Guid?)null).SetProperty(s => s.UpdatedAt, now),
                cancellationToken);
            category.DeletedAt = now;
            audit.Add(category.StationId, AuditActions.MusicCategoryDeleted, "music_category", id, category.Name);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Results.NoContent();
        }).RequireAccess(PortalAction.MusicLibrary, AccessLevel.Write);
    }

    private const string CategoryTaken = "category_taken";

    private static string? Name(CategoryRequest request) =>
        request.Name?.Trim() is { Length: > 0 and <= MusicCategory.MaxNameLength } name
            && !name.Any(char.IsControl)
                ? name
                : null;

    private static Task<bool> TakenAsync(
        PortalDbContext db, string name, Guid? except, CancellationToken cancellationToken) =>
#pragma warning disable CA1304, CA1311, CA1862 // Traduit en lower() par la base.
        db.MusicCategories.AnyAsync(c => c.Id != except && c.Name.ToLower() == name.ToLower(), cancellationToken);
#pragma warning restore CA1304, CA1311, CA1862

    /// <summary>Instant rendu à l'heure de la station.</summary>
    private static async Task<DateTimeOffset?> LocalAsync(
        PortalDbContext db, TimeProvider timeProvider, DateTimeOffset? instant, CancellationToken cancellationToken)
    {
        if (instant is not { } value)
        {
            return null;
        }

        var timeZone = await db.Stations.OrderBy(s => s.CreatedAt).Select(s => s.TimeZone)
            .FirstAsync(cancellationToken);
        return StationClock.TryCreate(timeZone, timeProvider)?.ToLocal(value) ?? value;
    }

    private static async Task<List<TrackSignature>> SignaturesAsync(
        PortalDbContext db, CancellationToken cancellationToken) =>
        await db.Tracks.AsNoTracking()
            .Where(t => t.RetiredAt == null)
            .Select(t => new TrackSignature(t.Id, t.Isrc, t.Artist, t.Title, t.LengthMs, t.Size))
            .ToListAsync(cancellationToken);

    private static TrackView View(Track t, bool duplicate) => new(
        t.Id, t.Title, t.Artist, t.Album, t.Genre, t.Isrc, t.Label, t.Composer, t.Language, t.Bpm, t.Energy,
        t.CategoryId, t.Tags, t.Path, t.LengthMs, t.RetiredAt, t.UpdatedAt, duplicate);

    private static bool CanWrite(HttpContext context) =>
        context.Features.GetRequiredFeature<SignedInUser>().Rights
            .Allows(PortalAction.MusicLibrary, AccessLevel.Write);

    private static int StatusOf(string error) => error switch
    {
        LibraryErrors.NotFound => StatusCodes.Status404NotFound,
        LibraryErrors.Changed or LibraryErrors.Retired or LibraryErrors.SoundPending => StatusCodes.Status409Conflict,
        LibraryErrors.Invalid or LibraryErrors.TooMany or LibraryErrors.UnknownCategory
            or LibraryErrors.InvalidCues =>
            StatusCodes.Status400BadRequest,
        _ => StatusCodes.Status503ServiceUnavailable, // AzuraCast : rien n'a été changé.
    };

    private static IResult NotFound() => ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound);
}
