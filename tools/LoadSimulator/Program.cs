using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

// Mesure de charge du portail sur une base remplie par seed.sql. Jamais sur une instance en service.
// Usage : LoadSimulator <url> <e-mail admin> <fichier du secret OTP> <mot de passe> [durée en secondes]
if (args.Length < 4)
{
    Console.Error.WriteLine("Usage : LoadSimulator <url> <e-mail admin> <fichier secret OTP> <mot de passe> [secondes]");
    return 2;
}

var url = new Uri(args[0]);
if (!url.IsLoopback)
{
    Console.Error.WriteLine("Refusé : la mesure ne vise qu'une instance locale.");
    return 2;
}

var (email, secret, password) = (args[1], (await File.ReadAllTextAsync(args[2])).Trim(), args[3]);
var duration = TimeSpan.FromSeconds(args.Length > 4 ? int.Parse(args[4], CultureInfo.InvariantCulture) : 120);
var measures = new ConcurrentDictionary<string, ConcurrentBag<(double Ms, int Status)>>(StringComparer.Ordinal);

var admin = await SignInAsync(email, password);
(await admin.PostAsJsonAsync("/api/session/otp", new { code = Totp(secret) })).EnsureSuccessStatusCode();

// Un studio associé, pour mesurer le plan qu'il lit.
var created = await admin.PostAsJsonAsync("/api/devices", new { name = "Charge", kind = "antennalive" });
created.EnsureSuccessStatusCode();
var code = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();
var studio = new HttpClient { BaseAddress = url };
var paired = await studio.PostAsJsonAsync("/api/studio/v1/pair", new { code });
paired.EnsureSuccessStatusCode();
studio.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
    "Bearer", (await paired.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString());

var users = new List<HttpClient>();
for (var n = 1; n <= 30; n++)
{
    users.Add(await SignInAsync($"charge{n}@example.test", password));
}

var today = DateOnly.FromDateTime(DateTime.UtcNow);
var lastYear = $"from={today.AddYears(-1):yyyy-MM-dd}&to={today:yyyy-MM-dd}";
var lastMonth = $"from={today.AddDays(-30):yyyy-MM-dd}&to={today:yyyy-MM-dd}";

string[] reads =
[
    "/api/session", "/api/dashboard", "/api/dashboard/on-air", "/api/shows", "/api/sounds", "/api/segments",
    "/api/slots", "/api/on-air", "/api/schedule", "/api/rundowns/", "/api/notifications/",
];
(string Name, string Path)[] reports =
[
    ("statistiques", "/api/statistics/audience"),
    ("statistiques", "/api/statistics/history"),
    ("statistiques", $"/api/airlog?{lastMonth}"),
    ("statistiques", "/api/campaigns"),
    ("statistiques", "/api/audit"),
    ("export CSV", $"/api/airlog/csv?{lastYear}"),
    ("export CSV", "/api/statistics/audience/csv"),
];

using var stop = new CancellationTokenSource(duration);
var work = new List<Task>();

// 30 personnes en même temps : une page toutes les 1 à 3 secondes.
work.AddRange(users.Select(client => LoopAsync(async () =>
{
    var path = reads[Random.Shared.Next(reads.Length)];
    await MeasureAsync("lectures", path, () => client.GetAsync(path));
    await Task.Delay(Random.Shared.Next(1000, 3000), stop.Token);
})));
work.Add(LoopAsync(async () =>
{
    var path = "/api/music/tracks?search=titre%20" + Random.Shared.Next(1, 20000);
    await MeasureAsync("lectures", "/api/music/tracks", () => admin.GetAsync(path));
    await Task.Delay(1000, stop.Token);
}));

// Grille publique intégrée au site de la station : 50 appels par seconde.
var open = new HttpClient { BaseAddress = url };
work.Add(LoopAsync(async () =>
{
    _ = MeasureAsync("grille publique", "/api/public/schedule", () => open.GetAsync("/api/public/schedule"));
    await Task.Delay(20, stop.Token);
}));

work.Add(LoopAsync(async () =>
{
    await MeasureAsync("plan du studio", "/api/studio/v1/plan", () => studio.GetAsync("/api/studio/v1/plan"));
    await Task.Delay(5000, stop.Token);
}));

work.Add(LoopAsync(async () =>
{
    foreach (var (name, path) in reports)
    {
        await MeasureAsync(name, path.Split('?')[0], () => admin.GetAsync(path));
        await Task.Delay(1000, stop.Token);
    }
}));

await Task.WhenAll(work);

// Seuils proposés à l'étape 12a, en millisecondes au 95e centile.
var limits = new Dictionary<string, double>(StringComparer.Ordinal)
{
    ["lectures"] = 300,
    ["grille publique"] = 300,
    ["plan du studio"] = 500,
    ["statistiques"] = 2000,
    ["export CSV"] = 10000,
};
var failed = false;
Console.WriteLine($"{"famille",-16} {"route",-32} {"appels",7} {"p50",8} {"p95",8} {"max",8}  statuts");
foreach (var (key, bag) in measures.OrderBy(m => m.Key, StringComparer.Ordinal))
{
    var (family, path) = (key.Split('|')[0], key.Split('|')[1]);
    var times = bag.Select(m => m.Ms).Order().ToArray();
    var p95 = times[(int)Math.Ceiling(times.Length * 0.95) - 1];
    var statuses = string.Join(' ', bag.GroupBy(m => m.Status).OrderBy(g => g.Key)
        .Select(g => $"{g.Key}×{g.Count()}"));
    var ok = p95 <= limits[family] && bag.All(m => m.Status is >= 200 and < 300);
    failed |= !ok;
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
        $"{family,-16} {path,-32} {times.Length,7} {times[times.Length / 2],8:F0} {p95,8:F0} {times[^1],8:F0}  {statuses}{(ok ? "" : "  <-- HORS SEUIL")}"));
}

return failed ? 1 : 0;

async Task LoopAsync(Func<Task> step)
{
    try
    {
        while (!stop.IsCancellationRequested)
        {
            await step();
        }
    }
    catch (OperationCanceledException) when (stop.IsCancellationRequested)
    {
    }
}

async Task MeasureAsync(string family, string path, Func<Task<HttpResponseMessage>> call)
{
    var watch = Stopwatch.StartNew();
    int status;
    try
    {
        using var response = await call();
        await response.Content.ReadAsByteArrayAsync();
        status = (int)response.StatusCode;
    }
    catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
    {
        status = 0;
    }

    measures.GetOrAdd($"{family}|{path}", _ => []).Add((watch.Elapsed.TotalMilliseconds, status));
}

async Task<HttpClient> SignInAsync(string account, string secretWord)
{
    // Le cookie __Host- est marqué Secure : le client l'envoie lui-même, l'instance mesurée étant en HTTP local.
    var client = new HttpClient(new HttpClientHandler { UseCookies = false })
    {
        BaseAddress = url,
        Timeout = TimeSpan.FromSeconds(60),
    };
    var response = await client.PostAsJsonAsync("/api/session", new { email = account, password = secretWord });
    response.EnsureSuccessStatusCode();
    var cookie = response.Headers.GetValues("Set-Cookie")
        .Single(c => c.StartsWith("__Host-portal_session=", StringComparison.Ordinal)).Split(';')[0];
    client.DefaultRequestHeaders.Add("Cookie", cookie);
    var session = await client.GetFromJsonAsync<JsonElement>("/api/session");
    client.DefaultRequestHeaders.Add("X-CSRF-Token", session.GetProperty("csrfToken").GetString());
    return client;
}

static string Totp(string base32)
{
    const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    var bits = string.Concat(base32.Select(c => Convert.ToString(alphabet.IndexOf(c), 2).PadLeft(5, '0')));
    var key = bits.Chunk(8).Where(b => b.Length == 8).Select(b => Convert.ToByte(new string(b), 2)).ToArray();
    Span<byte> counter = stackalloc byte[8];
    BinaryPrimitives.WriteInt64BigEndian(counter, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
#pragma warning disable CA5350 // RFC 6238 : HMAC-SHA1.
    var hash = HMACSHA1.HashData(key, counter);
#pragma warning restore CA5350
    var offset = hash[^1] & 0x0f;
    var value = (BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(offset)) & 0x7fffffff) % 1_000_000;
    return value.ToString("D6", CultureInfo.InvariantCulture);
}
