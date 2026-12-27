using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

namespace AzuraPortail.StudioSimulator;

public sealed record Inbox(int Version, IReadOnlyList<InboxMessage> Messages);

public sealed record InboxMessage(
    Guid Id, string Type, string Change, Guid PlanItemId, string Label, DateTimeOffset DueAt, long Revision,
    DateTimeOffset? SeenAt);

public sealed record Pairing(string Token, Guid DeviceId, string Name, string Kind);

public sealed record Hello(string Version, DateTimeOffset ServerTime, string StationName);

public sealed record Plan(int Version, long Revision, IReadOnlyList<PlanItem> Items);

public sealed record PlanItem(
    Guid Id,
    string Kind,
    string Label,
    DateTimeOffset DueAt,
    DateTimeOffset WindowEnd,
    string Mode,
    bool Locked,
    string? Intro,
    IReadOnlyList<PlanMedia> Media,
    string? Air = null);

public sealed record PlanMedia(
    Guid Id, int Position, string Role, string Title, string? Artist, int DurationMs, string Sha256,
    DateTimeOffset? ExpiresAt);

public sealed record DayRundowns(int Version, DateOnly Date, IReadOnlyList<DayRundown> Rundowns);

public sealed record DayRundown(
    Guid Id,
    Guid BlockKey,
    string Show,
    string Kind,
    DateTimeOffset Start,
    DateTimeOffset End,
    bool Orphan,
    IReadOnlyList<DayLine> Lines);

public sealed record DayLine(
    Guid Id,
    string Type,
    string Label,
    string? Artist,
    int DurationSeconds,
    DateTimeOffset Start,
    DateTimeOffset? FixedAt,
    bool ToCut,
    Guid? PlanItemId,
    DaySound? Sound);

public sealed record DaySound(Guid Id, string Role, int DurationMs, string Sha256, DateTimeOffset? ExpiresAt);

public sealed record PlayBody(
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    string Source,
    Guid? PlanItemId = null,
    Guid? MediaId = null,
    int? MediaPosition = null,
    string? Title = null,
    string? Artist = null,
    string? Isrc = null);

/// <summary>Erreur du portail : statut HTTP et <c>code</c> stable du ProblemDetails.</summary>
public sealed class StudioApiException(HttpStatusCode status, string code)
    : Exception($"{(int)status} {code}")
{
    public HttpStatusCode Status => status;

    public string Code => code;
}

/// <summary>
/// Faux appareil du studio, AntennaLive ou encodeur : le type est fixé par le code d'association.
/// Toujours à l'initiative de l'appareil (docs/api/studio-v1.openapi.json). Les routes marquées
/// « à venir » seront ajoutées avec leur étape.
/// </summary>
public sealed class StudioClient(HttpClient http)
{
    private const string Prefix = "api/studio/v1/";

    private readonly Dictionary<string, byte[]> _sounds = [];

    private readonly Dictionary<Guid, PlayBody> _pending = [];

    private string? _token;

    private EntityTagHeaderValue? _planTag;

    /// <summary>Dernier plan reçu, gardé pendant une coupure.</summary>
    public Plan? Plan { get; private set; }

    /// <summary>Passages terminés, pas encore accusés par le portail.</summary>
    public int PendingPlays => _pending.Count;

    public async Task<Pairing> PairAsync(string code, string version, CancellationToken cancellationToken)
    {
        using var response = await http.PostAsJsonAsync(Prefix + "pair", new { code, version }, cancellationToken);
        var pairing = await ReadAsync<Pairing>(response, cancellationToken);
        _token = pairing.Token;
        return pairing;
    }

    public async Task<Hello> HelloAsync(CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get, "hello", cancellationToken);
        return await ReadAsync<Hello>(response, cancellationToken);
    }

    /// <summary>Relit le plan. Faux s'il n'a pas changé.</summary>
    public async Task<bool> SyncPlanAsync(CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            HttpMethod.Get, "plan", cancellationToken, request =>
            {
                if (_planTag is not null)
                {
                    request.Headers.IfNoneMatch.Add(_planTag);
                }
            });
        if (response.StatusCode == HttpStatusCode.NotModified)
        {
            return false;
        }

        Plan = await ReadAsync<Plan>(response, cancellationToken);
        _planTag = response.Headers.ETag;
        return true;
    }

    public async Task<DayRundowns> RundownsAsync(DateOnly date, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            HttpMethod.Get, $"rundowns/{date:yyyy-MM-dd}", cancellationToken);
        return await ReadAsync<DayRundowns>(response, cancellationToken);
    }

    /// <summary>Copie un son. Faux si l'empreinte ne correspond pas : il n'est alors jamais jouable.</summary>
    public Task<bool> CopyAsync(PlanMedia sound, CancellationToken cancellationToken) =>
        CopyAsync(sound.Id, sound.Sha256, cancellationToken);

    public async Task<bool> CopyAsync(Guid id, string sha256, CancellationToken cancellationToken)
    {
        if (_sounds.ContainsKey(sha256))
        {
            return true;
        }

        using var response = await SendAsync(HttpMethod.Get, $"media/{id}", cancellationToken);
        await CheckAsync(response, cancellationToken);
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != sha256)
        {
            return false;
        }

        _sounds[sha256] = bytes;
        return true;
    }

    /// <summary>Un écran part entier, dans sa fenêtre, et seulement s'il est confié au studio dans le dernier plan reçu.</summary>
    public bool MayStart(PlanItem screen, DateTimeOffset now) => screen.Air == "studio"
        && now >= screen.DueAt && now <= screen.WindowEnd
        && screen.Media.All(m => IsPlayable(m) && !(m.ExpiresAt <= now));

    public bool IsPlayable(PlanMedia sound) => _sounds.ContainsKey(sound.Sha256);

    /// <summary>Note un passage terminé. Il part au prochain <see cref="SendPlaysAsync"/>.</summary>
    public void Finish(Guid eventId, PlayBody play) => _pending.Add(eventId, play);

    public void Finish(PlanItem item, PlanMedia sound, DateTimeOffset startedAt) => Finish(
        Guid.CreateVersion7(),
        new PlayBody(startedAt, startedAt.AddMilliseconds(sound.DurationMs), "deck_a", item.Id, sound.Id, sound.Position));

    /// <summary>Envoie les passages en attente. Chacun reste gardé jusqu'à son accusé.</summary>
    public async Task SendPlaysAsync(CancellationToken cancellationToken)
    {
        foreach (var (eventId, play) in _pending.ToList())
        {
            await PutPlayAsync(eventId, play, cancellationToken);
            _pending.Remove(eventId);
        }
    }

    public async Task PutPlayAsync(Guid eventId, PlayBody play, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            HttpMethod.Put, $"plays/{eventId}", cancellationToken, r => r.Content = JsonContent.Create(play));
        await CheckAsync(response, cancellationToken);
    }

    /// <summary>Éléments commencés dont le studio garde l'ancienne version.</summary>
    public IList<Guid> KeptItems { get; } = [];

    /// <summary>Faux encodeur : en diffusion, sans blanc.</summary>
    public async Task PutEncoderStateAsync(CancellationToken cancellationToken)
    {
        var state = new
        {
            streaming = true,
            silence = false,
            clipping = false,
            lufs = -16.0,
            recording = true,
            standby = false,
            version = "simulateur",
        };
        using var response = await SendAsync(
            HttpMethod.Put, "encoder/state", cancellationToken, r => r.Content = JsonContent.Create(state));
        await CheckAsync(response, cancellationToken);
    }

    public async Task PutStateAsync(bool live, CancellationToken cancellationToken)
    {
        var state = new
        {
            live,
            micOpen = false,
            planRevision = Plan?.Revision ?? 0,
            missingMedia = Plan?.Items.SelectMany(i => i.Media).DistinctBy(m => m.Id).Count(m => !IsPlayable(m)) ?? 0,
            pendingPlays = PendingPlays,
            keptItems = KeptItems,
        };
        using var response = await SendAsync(
            HttpMethod.Put, "state", cancellationToken, r => r.Content = JsonContent.Create(state));
        await CheckAsync(response, cancellationToken);
    }

    /// <summary>Changements de dernière minute à signaler à l'animateur.</summary>
    public async Task<Inbox> InboxAsync(CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get, "inbox", cancellationToken);
        return await ReadAsync<Inbox>(response, cancellationToken);
    }

    public async Task SeenAsync(Guid id, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Post, $"inbox/{id}/seen", cancellationToken);
        await CheckAsync(response, cancellationToken);
    }

    public async Task PutMarkerAsync(
        Guid eventId, DateTimeOffset at, string? label, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            HttpMethod.Put, $"events/{eventId}", cancellationToken,
            r => r.Content = JsonContent.Create(new { type = "marker", at, label }));
        await CheckAsync(response, cancellationToken);
    }

    /// <summary>Requête avec le jeton, sans contrôle de la réponse.</summary>
    public async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, CancellationToken cancellationToken, Action<HttpRequestMessage>? configure = null)
    {
        using var request = new HttpRequestMessage(method, Prefix + path);
        request.Headers.Authorization = _token is null ? null : new AuthenticationHeaderValue("Bearer", _token);
        configure?.Invoke(request);
        return await http.SendAsync(request, cancellationToken);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        await CheckAsync(response, cancellationToken);
        return (await response.Content.ReadFromJsonAsync<T>(cancellationToken))!;
    }

    private static async Task CheckAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            throw new StudioApiException(response.StatusCode, problem.GetProperty("code").GetString()!);
        }
    }
}
