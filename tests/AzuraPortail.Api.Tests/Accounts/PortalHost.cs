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

/// <summary>API complète sur une base jetable, avec heure réglable et OTP simulé.</summary>
internal sealed class PortalHost : IAsyncDisposable
{
    public const string Password = "Grille-du-matin-42";

    private readonly WebApplicationFactory<Program> _factory;

    private PortalHost()
    {
        var connectionString = $"{PortalFactory.ServerConnectionString};Database=test_{Guid.NewGuid():N}";
        _factory = new PortalFactory(connectionString).WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Portal:PublicUrl", "https://portail.example");
            builder.UseSetting("Portal:TrustedProxies:0", "10.0.0.0/8");
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<TimeProvider>(Time);
                services.AddSingleton<IOtpStatus>(Otp);
                services.AddSingleton<IMailSender>(Mail);
                services.AddSingleton(new NotificationType(TestEvent, "Essai {n}", "Détail {n}"));
            });
        });
    }

    /// <summary>Genre factice : aucun vrai événement n'est encore regroupable.</summary>
    public const string TestEvent = "test.event";

    public TestMail Mail { get; } = new();

    public TestTime Time { get; } = new();

    public TestOtp Otp { get; } = new();

    public IServiceProvider Services => _factory.Services;

    public TestServer Server => _factory.Server;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static async Task<PortalHost> StartAsync(bool withStation = true)
    {
        var host = new PortalHost();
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
            Otp.Active.Add(user!.Id);
        }

        return user!.Id;
    }

    public async Task<PortalClient> SignInAsync(string email)
    {
        var client = Client();
        Assert.Equal(HttpStatusCode.NoContent, (await client.LoginAsync(email, Password)).StatusCode);
        return client;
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

internal sealed class TestOtp : IOtpStatus
{
    public HashSet<Guid> Active { get; } = [];

    public Task<bool> IsActiveAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(Active.Contains(userId));
}

/// <summary>Navigateur minimal : garde le cookie de session et le jeton anti-CSRF.</summary>
internal sealed class PortalClient(HttpClient http)
{
    public string? Cookie { get; set; }

    /// <summary>Cookie qui reconnaît le navigateur, gardé d'une connexion à l'autre.</summary>
    public string? Device { get; set; }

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

    public Task<HttpResponseMessage> GetAsync(string path) => SendAsync(HttpMethod.Get, path);

    public Task<HttpResponseMessage> PostAsync(string path, object? body = null) =>
        SendAsync(HttpMethod.Post, path, body);

    public Task<HttpResponseMessage> PutAsync(string path, object body) => SendAsync(HttpMethod.Put, path, body);

    public Task<HttpResponseMessage> DeleteAsync(string path) => SendAsync(HttpMethod.Delete, path);

    public async Task<JsonElement> JsonAsync(string path)
    {
        var response = await GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Token);
    }

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        var sent = string.Join("; ", new[] { Cookie, Device }.OfType<string>());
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
