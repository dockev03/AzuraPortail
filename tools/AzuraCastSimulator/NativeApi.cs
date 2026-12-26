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
            station.Read(s => s.Library.All.Select(Media).ToList()));

        group.MapGet("/file/{id:int}", (int id, SimStation station) => station.Read(s =>
            s.Library.All.FirstOrDefault(media => media.Id == id) is { } found
                ? Results.Json(Media(found))
                : Results.Json(Error(404, "Record not found"), statusCode: 404)));

        group.MapPut("/file/{id:int}", (int id, Tags body, SimStation station) =>
        {
            var found = false;
            station.Write(s => found = s.Library.SetTags(
                id, body.Title, body.Artist, body.Album, body.Genre, body.Isrc));
            return found ? Results.Json(Created) : Results.Json(Error(404, "Record not found"), statusCode: 404);
        });

        group.MapGet("/files/list", (string currentDirectory, SimStation station) => station.Read(s =>
            s.Library.List(currentDirectory)
                .Select(entry => new
                {
                    path = entry.Path,
                    type = entry.Media is null ? "directory" : "media",
                    media = entry.Media is null ? null : Media(entry.Media),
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

    private static object Media(SimMedia media) => new
    {
        id = media.Id,
        unique_id = media.UniqueId,
        path = media.Path,
        length = media.Length,
        title = media.Title,
        artist = media.Artist,
        album = media.Album,
        genre = media.Genre,
        isrc = media.Isrc,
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

    private sealed record Tags(string? Title, string? Artist, string? Album, string? Genre, string? Isrc);

    private sealed record MakeDirectory(string? CurrentDirectory, string? Name);
}
