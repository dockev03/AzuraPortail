using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace AzuraPortail.Infrastructure.AzuraCast;

public sealed class AzuraCastClient(HttpClient http, IOptions<AzuraCastOptions> options) : IAzuraCastClient
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = new NativeNaming(),
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    public Task<NowPlaying> GetNowPlayingAsync(CancellationToken cancellationToken) =>
        GetAsync<NowPlaying>($"api/nowplaying/{Station}", cancellationToken);

    public async Task<bool> HasAdminAccessAsync(CancellationToken cancellationToken)
    {
        _ = Station; // liaison incomplète : même refus que pour les autres appels
        using var request = new HttpRequestMessage(HttpMethod.Get, "api/admin/users");
        try
        {
            using var response = await AzuraCastHttp.SendAsync(
                http, request, cancellationToken, HttpCompletionOption.ResponseHeadersRead);
            return true;
        }
        catch (AzuraCastException exception)
            when (exception.Code is not (AzuraCastErrors.Unreachable or AzuraCastErrors.Timeout))
        {
            return false;
        }
    }

    public async Task<IReadOnlyList<AzuraCastMedia>> GetFilesAsync(CancellationToken cancellationToken) =>
        await GetAsync<List<AzuraCastMedia>>($"api/station/{Station}/files", cancellationToken);

    public Task<AzuraCastMedia> GetFileAsync(int id, CancellationToken cancellationToken) =>
        GetAsync<AzuraCastMedia>(
            string.Create(CultureInfo.InvariantCulture, $"api/station/{Station}/file/{id}"), cancellationToken);

    public Task SetTagsAsync(int id, string title, string artist, CancellationToken cancellationToken) =>
        UpdateTagsAsync(
            id,
            new Dictionary<string, string> { ["title"] = title, ["artist"] = artist },
            cancellationToken);

    public Task UpdateTagsAsync(
        int id,
        IReadOnlyDictionary<string, string> tags,
        CancellationToken cancellationToken) =>
        PutAsync(File(id), tags, cancellationToken);

    public Task UpdateCuesAsync(
        int id, IReadOnlyDictionary<string, double?> cues, CancellationToken cancellationToken) =>
        PutAsync(File(id), new { extra_metadata = cues }, cancellationToken);

    public async Task<bool> DownloadAsync(
        int id, Stream target, long maxBytes, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{File(id)}/play");
        using var response = await AzuraCastHttp.SendAsync(
            http, request, cancellationToken, HttpCompletionOption.ResponseHeadersRead);
        if (response.Content.Headers.ContentLength > maxBytes)
        {
            return false;
        }

        try
        {
            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
            var buffer = new byte[128 * 1024];
            long total = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
            {
                if ((total += read) > maxBytes)
                {
                    return false;
                }

                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }
        }
        catch (HttpIOException exception)
        {
            throw new AzuraCastException(
                AzuraCastErrors.Unreachable, "Lecture du son interrompue.", inner: exception);
        }

        return true;
    }

    public async Task<IReadOnlyList<AzuraCastPlaylist>> GetPlaylistsAsync(CancellationToken cancellationToken) =>
        await GetAsync<List<AzuraCastPlaylist>>($"api/station/{Station}/playlists", cancellationToken);

    public async Task<AzuraCastPlaylist> CreatePlaylistAsync(
        string name, int weight, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"api/station/{Station}/playlists")
        {
            Content = JsonContent.Create(new { name, weight }),
        };
        using var response = await AzuraCastHttp.SendAsync(http, request, cancellationToken);
        return await AzuraCastHttp.ReadAsync<AzuraCastPlaylist>(response, Json, cancellationToken);
    }

    public Task UpdatePlaylistAsync(
        int id, IReadOnlyDictionary<string, object> changes, CancellationToken cancellationToken) =>
        PutAsync(
            string.Create(CultureInfo.InvariantCulture, $"api/station/{Station}/playlist/{id}"),
            changes,
            cancellationToken);

    public Task SetFilePlaylistsAsync(
        int id, IReadOnlyList<int> playlists, CancellationToken cancellationToken) =>
        PutAsync(File(id), new { playlists }, cancellationToken);

    private string File(int id) =>
        string.Create(CultureInfo.InvariantCulture, $"api/station/{Station}/file/{id}");

    private async Task PutAsync<T>(string path, T body, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, path) { Content = JsonContent.Create(body) };
        using var response = await AzuraCastHttp.SendAsync(http, request, cancellationToken);
        await EnsureAcceptedAsync(response, cancellationToken);
    }

    public async Task<IReadOnlyList<AzuraCastEntry>> ListDirectoryAsync(
        string directory,
        CancellationToken cancellationToken) =>
        await GetAsync<List<AzuraCastEntry>>(
            $"api/station/{Station}/files/list?flushCache=true&currentDirectory={Uri.EscapeDataString(directory)}",
            cancellationToken);

    public async Task CreateDirectoryAsync(string parent, string name, CancellationToken cancellationToken)
    {
        PortalPaths.EnsureName(name);
        PortalPaths.EnsureDirectory(parent.Length == 0 ? name : $"{parent}/{name}");

        using var request = new HttpRequestMessage(HttpMethod.Post, $"api/station/{Station}/files/mkdir")
        {
            Content = JsonContent.Create(new { currentDirectory = parent, name }),
        };
        using var response = await AzuraCastHttp.SendAsync(http, request, cancellationToken);
        await EnsureAcceptedAsync(response, cancellationToken);
    }

    public async Task<AzuraCastMedia> UploadAsync(
        string directory,
        string fileName,
        Stream content,
        CancellationToken cancellationToken)
    {
        PortalPaths.EnsureDirectory(directory);
        PortalPaths.EnsureName(fileName);
        if (!content.CanSeek || content.Length == 0)
        {
            throw new ArgumentException("Le son doit être non vide et de taille connue.", nameof(content));
        }

        await UploadChunksAsync(directory, fileName, content, cancellationToken);

        // La réponse d'envoi ne décrit pas le média créé : on le relit dans son dossier.
        var path = $"{directory}/{fileName}";
        var entries = await ListDirectoryAsync(directory, cancellationToken);
        return entries.FirstOrDefault(entry => entry.Path == path)?.Media
            ?? throw new AzuraCastException(
                AzuraCastErrors.InvalidResponse, "Le son envoyé est introuvable dans AzuraCast.");
    }

    private int Station => AzuraCastHttp.Require(options).StationId;

    private async Task UploadChunksAsync(
        string directory,
        string fileName,
        Stream content,
        CancellationToken cancellationToken)
    {
        var chunkSize = options.Value.UploadChunkBytes;
        var total = content.Length;
        var chunks = (int)((total + chunkSize - 1) / chunkSize);
        var identifier = Guid.NewGuid().ToString("N");
        var buffer = new byte[(int)Math.Min(chunkSize, total)];
        content.Position = 0;

        for (var number = 1; number <= chunks; number++)
        {
            var length = (int)Math.Min(chunkSize, total - content.Position);
            await content.ReadExactlyAsync(buffer.AsMemory(0, length), cancellationToken);

            using var form = new MultipartFormDataContent
            {
                { Field(directory), "currentDirectory" },
                { Field(identifier), "flowIdentifier" },
                { Field(number), "flowChunkNumber" },
                { Field(chunks), "flowTotalChunks" },
                { Field(total), "flowTotalSize" },
                { Field(length), "flowCurrentChunkSize" },
                { Field(fileName), "flowFilename" },
                { Field(fileName), "flowRelativePath" },
                { new ByteArrayContent(buffer, 0, length), "file", "blob" },
            };
            using var request = new HttpRequestMessage(HttpMethod.Post, $"api/station/{Station}/files/upload")
            {
                Content = form,
            };
            using var response = await AzuraCastHttp.SendAsync(http, request, cancellationToken);

            if (number == chunks)
            {
                await EnsureAcceptedAsync(response, cancellationToken);
            }
        }
    }

    private static StringContent Field(IFormattable value) =>
        new(value.ToString(null, CultureInfo.InvariantCulture));

    private static StringContent Field(string value) => new(value);

    /// <summary>AzuraCast peut refuser avec un statut 2xx et <c>success: false</c>.</summary>
    private static async Task EnsureAcceptedAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var status = await AzuraCastHttp.ReadAsync<AzuraCastStatus>(response, Json, cancellationToken);
        if (!status.Success)
        {
            throw new AzuraCastException(
                AzuraCastErrors.Rejected,
                status.Message ?? "AzuraCast a refusé la demande.",
                response.StatusCode);
        }
    }

    private async Task<T> GetAsync<T>(string path, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        using var response = await AzuraCastHttp.SendAsync(http, request, cancellationToken);
        return await AzuraCastHttp.ReadAsync<T>(response, Json, cancellationToken);
    }

    /// <summary>snake_case, sauf <c>now_playing</c> dont la propriété évite le nom du type.</summary>
    private sealed class NativeNaming : JsonNamingPolicy
    {
        public override string ConvertName(string name) =>
            name == nameof(NowPlaying.NowPlayingTrack) ? "now_playing" : SnakeCaseLower.ConvertName(name);
    }
}
