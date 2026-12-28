using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AzuraPortail.Api.Accounts;
using AzuraPortail.Core;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Accounts;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Mail;
using AzuraPortail.Infrastructure.Notifications;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Api.Tests.Accounts;

/// <summary>API complète sur une base jetable, avec heure réglable. Les codes OTP sont de vrais codes.</summary>
internal sealed class PortalHost : IAsyncDisposable
{
    public const string Password = "Grille-du-matin-42";

    private readonly WebApplicationFactory<Program> _factory;

    private PortalHost(Action<IServiceCollection>? configure, string? environment, bool kestrel)
    {
        var connectionString = $"{PortalFactory.ServerConnectionString};Database=test_{Guid.NewGuid():N}";
        _factory = new PortalFactory(connectionString).WithWebHostBuilder(builder =>
        {
            if (environment is not null)
            {
                // Hors développement, rien ne vient d'appsettings.Development.json : tout est réglé ici.
                builder.UseEnvironment(environment);
                builder.UseSetting("Portal:SecretKey", Convert.ToBase64String(new byte[32]));
            }

            builder.UseSetting("Audio:Path", AudioPath);
            builder.UseSetting("Archive:Path", Path.Combine(AudioPath, "archive"));
            builder.UseSetting("Portal:PublicUrl", "https://portail.example");
            builder.UseSetting("Portal:TrustedProxies:0", "10.0.0.0/8");
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<TimeProvider>(Time);
                services.AddSingleton<IMailSender>(Mail);
                services.AddSingleton(new NotificationType(TestEvent, "Essai {n}", "Détail {n}"));
                configure?.Invoke(services);
            });
        });
        if (kestrel)
        {
            // Un vrai serveur : le serveur de test n'applique pas les limites de corps.
            _factory.UseKestrel(0);
        }
    }

    /// <summary>Genre factice : aucun vrai événement n'est encore regroupable.</summary>
    public const string TestEvent = "test.event";

    /// <summary>Dossier des sons, propre à cet hôte.</summary>
    public string AudioPath { get; } = Path.Combine(Path.GetTempPath(), $"azuraportail-{Guid.NewGuid():N}");

    public TestMail Mail { get; } = new();

    public TestTime Time { get; } = new();

    /// <summary>L'application d'authentification de chaque personne.</summary>
    public Dictionary<string, TestPhone> Phones { get; } = [];

    public IServiceProvider Services => _factory.Services;

    public TestServer Server => _factory.Server;

    /// <summary>Client HTTP brut, sans cookies.</summary>
    public HttpClient Raw() => _factory.CreateClient();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static async Task<PortalHost> StartAsync(
        bool withStation = true, Action<IServiceCollection>? configure = null, string? environment = null,
        bool kestrel = false)
    {
        var host = new PortalHost(configure, environment, kestrel);
        await host.WithDbAsync(async db =>
        {
            await db.Database.MigrateAsync(Token);
            if (withStation)
            {
                db.Stations.Add(new Station { Name = "Test", TimeZone = "Europe/Paris", Language = "fr" });
                await db.SaveChangesAsync(Token);
            }
        });
        return host;
    }

    public PortalClient Client() => new(_factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        HandleCookies = false,
        AllowAutoRedirect = false,
    }));

    public async Task WithDbAsync(Func<PortalDbContext, Task> action)
    {
        await using var scope = Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<PortalDbContext>());
    }

    /// <summary>Joue les travaux dus, comme le ferait le worker.</summary>
    public async Task RunJobsAsync()
    {
        var runner = Services.GetRequiredService<JobRunner>();
        while (await runner.RunNextAsync(Token))
        {
        }
    }

    public async Task<Guid> AddShowAsync(string name)
    {
        var id = Guid.Empty;
        await WithDbAsync(async db =>
        {
            var show = new Show { StationId = await db.Stations.Select(s => s.Id).SingleAsync(Token), Name = name };
            db.Shows.Add(show);
            await db.SaveChangesAsync(Token);
            id = show.Id;
        });
        return id;
    }

    /// <summary>Compte prêt à l'emploi, mot de passe choisi par la vraie route.</summary>
    public async Task<Guid> AddUserAsync(string email, bool otp, params Grant[] grants)
    {
        await using var scope = Services.CreateAsyncScope();
        var (error, user, invitation) = await scope.ServiceProvider.GetRequiredService<AccountService>()
            .InviteAsync(email, email.Split('@')[0], grants, Token);
        Assert.Null(error);
        var accepted = await Client().PostAsync(
            "/api/invitations/accept", new { invitation!.Token, Password });
        Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
        if (otp)
        {
            await EnableOtpAsync(user!.Id, email, scope.ServiceProvider);
        }

        return user!.Id;
    }

    public async Task<PortalClient> SignInAsync(string email)
    {
        var client = Client();
        Assert.Equal(HttpStatusCode.NoContent, (await client.LoginAsync(email, Password)).StatusCode);
        if (Phones.ContainsKey(email))
        {
            Assert.Equal(HttpStatusCode.NoContent, (await client.SendCodeAsync(NextCode(email))).StatusCode);
        }

        return client;
    }

    /// <summary>Un code jamais utilisé. Avance l'heure si ceux du moment ont tous servi.</summary>
    public string NextCode(string email)
    {
        var phone = Phones[email];
        phone.LastStep = Math.Max(phone.LastStep + 1, Totp.StepAt(Time.Now) - Totp.Tolerance);
        var ahead = phone.LastStep - Totp.StepAt(Time.Now) - Totp.Tolerance;
        if (ahead > 0)
        {
            Time.Now += TimeSpan.FromSeconds(ahead * Totp.StepSeconds);
        }

        return Totp.Code(phone.Secret, phone.LastStep);
    }

    private async Task EnableOtpAsync(Guid userId, string email, IServiceProvider services)
    {
        var otp = services.GetRequiredService<OtpService>();
        Phones[email] = TestPhone.Scan((await otp.StartAsync(userId, Token)).Secret);
        Assert.NotNull(await otp.ConfirmAsync(userId, Guid.Empty, NextCode(email), Token));
    }

    public async Task<(PortalClient Client, Guid Id)> AdminAsync()
    {
        var id = await AddUserAsync("admin@example.test", otp: true, new Grant(Role.Admin, null));
        return (await SignInAsync("admin@example.test"), id);
    }

    public async ValueTask DisposeAsync()
    {
        await WithDbAsync(db => db.Database.EnsureDeletedAsync(CancellationToken.None));
        await _factory.DisposeAsync();
        if (Directory.Exists(AudioPath))
        {
            Directory.Delete(AudioPath, recursive: true);
        }
    }
}

/// <summary>Faux serveur d'envoi : garde les e-mails, ou échoue comme un SMTP en panne.</summary>
internal sealed class TestMail : IMailSender
{
    private readonly Lock _lock = new();

    public List<OutgoingMail> Sent { get; } = [];

    public bool Down { get; set; }

    public Task SendAsync(OutgoingMail mail, CancellationToken cancellationToken)
    {
        if (Down)
        {
            throw new IOException("Serveur SMTP injoignable.");
        }

        lock (_lock)
        {
            Sent.Add(mail);
        }

        return Task.CompletedTask;
    }
}

internal sealed class TestTime : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;
}

internal sealed class TestPhone(byte[] secret)
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public byte[] Secret => secret;

    public long LastStep { get; set; }

    /// <summary>Lit le secret affiché, comme le ferait une application.</summary>
    public static TestPhone Scan(string base32)
    {
        var bits = string.Concat(base32.Select(c => Convert.ToString(Alphabet.IndexOf(c, StringComparison.Ordinal), 2).PadLeft(5, '0')));
        return new([.. bits.Chunk(8).Where(b => b.Length == 8).Select(b => Convert.ToByte(new string(b), 2))]);
    }
}

/// <summary>Navigateur minimal : garde le cookie de session et le jeton anti-CSRF.</summary>
internal sealed class PortalClient(HttpClient http)
{
    public string? Cookie { get; set; }

    /// <summary>Cookie qui reconnaît le navigateur, gardé d'une connexion à l'autre.</summary>
    public string? Device { get; set; }

    /// <summary>Cookie de l'appareil de confiance.</summary>
    public string? Trusted { get; set; }

    public string? Csrf { get; set; }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("code").GetString();

    public async Task<HttpResponseMessage> LoginAsync(string email, string password)
    {
        var response = await PostAsync("/api/session", new { email, password });
        if (response.IsSuccessStatusCode)
        {
            var cookies = response.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]).ToList();
            Cookie = cookies.Single(c => c.StartsWith(SessionAuthentication.CookieName, StringComparison.Ordinal));
            Device = cookies.Single(c => c.StartsWith(SessionAuthentication.DeviceCookieName, StringComparison.Ordinal));
            Csrf = (await JsonAsync("/api/session")).GetProperty("csrfToken").GetString();
        }

        return response;
    }

    public async Task<HttpResponseMessage> SendCodeAsync(string code, bool trustDevice = false)
    {
        var response = await PostAsync("/api/session/otp", new { code, trustDevice });
        if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            Trusted = cookies.Select(c => c.Split(';')[0]).SingleOrDefault(c =>
                c.StartsWith(SessionAuthentication.TrustedDeviceCookieName, StringComparison.Ordinal)) ?? Trusted;
        }

        return response;
    }

    public Task<HttpResponseMessage> GetAsync(string path) => SendAsync(HttpMethod.Get, path);

    public Task<HttpResponseMessage> PostAsync(string path, object? body = null) =>
        SendAsync(HttpMethod.Post, path, body);

    public Task<HttpResponseMessage> PutAsync(string path, object body) => SendAsync(HttpMethod.Put, path, body);

    /// <summary>Envoie des octets bruts, comme le navigateur pour un morceau ou une image.</summary>
    public Task<HttpResponseMessage> PutBytesAsync(string path, byte[] data, string? chunkHash = null) =>
        SendAsync(HttpMethod.Put, path, new ByteArrayContent(data), chunkHash);

    public Task<HttpResponseMessage> DeleteAsync(string path) => SendAsync(HttpMethod.Delete, path);

    public async Task<JsonElement> JsonAsync(string path)
    {
        var response = await GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Token);
    }

    public async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, object? body = null, string? chunkHash = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = body as HttpContent ?? JsonContent.Create(body);
        }

        if (chunkHash is not null)
        {
            request.Headers.Add(AudioEndpoints.ChunkHashHeader, chunkHash);
        }

        var sent = string.Join("; ", new[] { Cookie, Device, Trusted }.OfType<string>());
        if (sent.Length > 0)
        {
            request.Headers.Add("Cookie", sent);
        }

        if (Csrf is not null)
        {
            request.Headers.Add(SessionAuthentication.CsrfHeader, Csrf);
        }

        return await http.SendAsync(request, Token);
    }
}
