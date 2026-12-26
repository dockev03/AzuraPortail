namespace AzuraCastSimulator;

/// <summary>Sous-ensemble de l'API d'AzuraCast 0.24.3, en snake_case.</summary>
public static class NativeApi
{
    public static void MapNativeApi(this IEndpointRouteBuilder routes, int stationId)
    {
        routes.MapGet($"/api/nowplaying/{stationId}", (SimStation station, HttpRequest request) =>
            station.Read(s => NowPlaying(s, $"{request.Scheme}://{request.Host}{StreamApi.Path}")));

        var group = routes.MapGroup($"/api/station/{stationId}");

        group.MapGet("/files", (SimStation station) =>
            station.Read(s => s.Library.All.Select(media => Media(s.Library, media)).ToList()));

        group.MapGet("/file/{id:int}", (int id, SimStation station) => station.Read(s =>
            s.Library.All.FirstOrDefault(media => media.Id == id) is { } found
                ? Results.Json(Media(s.Library, found))
                : Results.Json(Error(404, "Record not found"), statusCode: 404)));

        // Ouvert à un compte limité à la bibliothèque, comme sur la 0.24.3.
        group.MapGet("/file/{id:int}/play", (int id, SimStation station) =>
            station.Read(s => s.Library.All.FirstOrDefault(media => media.Id == id)) is { } found
                ? Results.File(SimSound.Wav(found), "audio/x-wav", enableRangeProcessing: true)
                : Results.Json(Error(404, "Record not found"), statusCode: 404));

        group.MapPut("/file/{id:int}", (int id, Tags body, SimStation station) =>
        {
            var found = false;
            station.Write(s =>
            {
                found = s.Library.SetTags(id, body.Title, body.Artist, body.Album, body.Genre, body.Isrc);
                if (found && body.ExtraMetadata is not null)
                {
                    s.Library.SetCues(id, body.ExtraMetadata);
                }

                if (found && body.Playlists is not null)
                {
                    s.Library.SetPlaylists(id, body.Playlists);
                }
            });
            return found ? Results.Json(Created) : Results.Json(Error(404, "Record not found"), statusCode: 404);
        });

        group.MapGet("/playlists", (SimStation station) =>
            station.Read(s => s.Library.Playlists.Select(Playlist).ToList()));

        group.MapPost("/playlists", (PlaylistBody body, SimStation station) => station.Read(s =>
            string.IsNullOrEmpty(body.Name)
                ? Results.Json(Error(400, "name: This value should not be blank."), statusCode: 400)
                : Results.Json(Playlist(s.Library.AddPlaylist(body.Name, body.Weight ?? 3)))));

        group.MapPut("/playlist/{id:int}", (int id, PlaylistBody body, SimStation station) => station.Read(s =>
            s.Library.ChangePlaylist(id, playlist => playlist with
            {
                Name = body.Name ?? playlist.Name,
                Weight = body.Weight is { } weight ? (weight < 1 ? 3 : weight) : playlist.Weight,
                IsEnabled = body.IsEnabled ?? playlist.IsEnabled,
            })
                ? Results.Json(Created)
                : Results.Json(Error(404, "Record not found"), statusCode: 404)));

        group.MapGet("/files/list", (string currentDirectory, SimStation station) => station.Read(s =>
            s.Library.List(currentDirectory)
                .Select(entry => new
                {
                    path = entry.Path,
                    type = entry.Media is null ? "directory" : "media",
                    media = entry.Media is null ? null : Media(s.Library, entry.Media),
                })
                .ToList()));

        group.MapPost("/files/mkdir", (MakeDirectory body, SimStation station) =>
        {
            if (string.IsNullOrEmpty(body.Name))
            {
                return Results.Json(Error(400, "No directory specified"), statusCode: 400);
            }

            station.Write(s => s.Library.CreateDirectory($"{body.CurrentDirectory}/{body.Name}"));
            return Results.Json(Created);
        });

        group.MapPost("/files/upload", async (HttpRequest request, SimStation station, SimUploads uploads) =>
        {
            var form = await request.ReadFormAsync(request.HttpContext.RequestAborted);
            var file = form.Files.GetFile("file");
            if (file is null
                || !int.TryParse(form["flowChunkNumber"], out var number)
                || !int.TryParse(form["flowTotalChunks"], out var chunks)
                || !long.TryParse(form["flowTotalSize"], out var total)
                || !long.TryParse(form["flowCurrentChunkSize"], out var size)
                || file.Length != size)
            {
                return Results.Json(Error(500, "No file uploaded."), statusCode: 500);
            }

            var identifier = form["flowIdentifier"].ToString();
            var received = uploads.Add(identifier, number, size);
            if (number < chunks)
            {
                return Results.Ok();
            }

            uploads.Remove(identifier);
            if (received.Count != chunks || received.Bytes != total)
            {
                return Results.NoContent();
            }

            var path = $"{form["currentDirectory"]}/{form["flowRelativePath"]}".Trim('/');
            station.Write(s => s.Library.Add(path));
            return Results.Json(Created);
        });
    }

    public static object Error(int code, string message) =>
        new { code, type = "Error", message, success = false };

    private static readonly object Created = new { success = true, message = "Record created successfully." };

    private static object Playlist(SimPlaylist playlist) => new
    {
        id = playlist.Id,
        name = playlist.Name,
        type = playlist.Type,
        source = playlist.Source,
        weight = playlist.Weight,
        is_enabled = playlist.IsEnabled,
        is_jingle = playlist.IsJingle,
        backend_options = new[] { "" },
        schedule_items = Array.Empty<object>(),
    };

    private static object Media(SimLibrary library, SimMedia media) => new
    {
        playlists = media.Playlists.Select(id => (Id: id, Folder: (string?)null))
            .Concat(media.FolderPlaylists.Select(id => (Id: id, Folder: (string?)"musique")))
            .Select(p => new { id = p.Id, name = library.Playlists.Find(x => x.Id == p.Id)?.Name, folder = p.Folder })
            .ToList(),
        id = media.Id,
        unique_id = media.UniqueId,
        path = media.Path,
        length = media.Length,
        title = media.Title,
        artist = media.Artist,
        album = media.Album,
        genre = media.Genre,
        isrc = media.Isrc,
        extra_metadata = new
        {
            amplify = media.Cues.Amplify,
            cross_start_next = media.Cues.CrossStartNext,
            cue_in = media.Cues.CueIn,
            cue_out = media.Cues.CueOut,
            fade_in = media.Cues.FadeIn,
            fade_out = media.Cues.FadeOut,
        },
        size = media.Size,
        custom_fields = media.CustomFields,
    };

    private static object NowPlaying(SimStation station, string listenUrl)
    {
        object? nowPlaying = null;
        if (station.Current is var (media, startedAt))
        {
            var elapsed = (int)(station.Clock.Now - startedAt).TotalSeconds;
            nowPlaying = new
            {
                played_at = startedAt.ToUnixTimeSeconds(),
                duration = (int)media.Length,
                elapsed,
                remaining = Math.Max(0, (int)media.Length - elapsed),
                song = new { text = $"{media.Artist} - {media.Title}", artist = media.Artist, title = media.Title },
            };
        }

        return new
        {
            listeners = new { total = station.Listeners, unique = station.Listeners, current = station.Listeners },
            live = new
            {
                is_live = station.IsLive,
                streamer_name = station.Streamer,
                broadcast_start = station.LiveSince?.ToUnixTimeSeconds(),
            },
            now_playing = nowPlaying,
            station = new { listen_url = listenUrl },
            is_online = true,
        };
    }

    private sealed record Tags(
        string? Title,
        string? Artist,
        string? Album,
        string? Genre,
        string? Isrc,
        int[]? Playlists,
        [property: System.Text.Json.Serialization.JsonPropertyName("extra_metadata")]
        Dictionary<string, double?>? ExtraMetadata);

    private sealed record PlaylistBody(
        string? Name,
        int? Weight,
        [property: System.Text.Json.Serialization.JsonPropertyName("is_enabled")] bool? IsEnabled);

    private sealed record MakeDirectory(string? CurrentDirectory, string? Name);
}
