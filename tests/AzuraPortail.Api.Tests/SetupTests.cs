using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AzuraPortail.Api.Accounts;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Mail;
using MailKit.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace AzuraPortail.Api.Tests;

/// <summary>INS-05 : assistant de première configuration.</summary>
public sealed class SetupTests
{
    private const string Path = "/api/settings/setup";
    private const string AzuraCastTest = Path + "/tests/azuracast";
    private const string MailTest = Path + "/tests/mail";
    private const string ApiKey = "cle-secrete-azuracast";
    private const string SmtpUser = "compte-smtp-secret";
    private const string SmtpPassword = "mot-de-passe-smtp-secret";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("GET", Path)]
    [InlineData("PUT", Path + "/steps/admin")]
    [InlineData("PUT", Path + "/dismissed")]
    [InlineData("POST", AzuraCastTest)]
    [InlineData("POST", MailTest)]
    public async Task Only_an_admin_with_otp_gets_in(string method, string path)
    {
        var azuraCast = new FakeAzuraCast();
        await using var host = await StartAsync(azuraCast);
        await host.AddUserAsync("manager@example.test", otp: true, new Grant(Role.StationManager, null));
        await host.AddUserAsync("new-admin@example.test", otp: false, new Grant(Role.Admin, null));
        var anonymous = host.Client();
        var manager = await host.SignInAsync("manager@example.test");
        var adminWithoutOtp = await host.SignInAsync("new-admin@example.test");
        var mails = host.Mail.Sent.Count;

        foreach (var (client, status) in new[]
        {
            (anonymous, HttpStatusCode.Unauthorized),
            (manager, HttpStatusCode.Forbidden),
            (adminWithoutOtp, HttpStatusCode.Forbidden),
        })
        {
            var response = await client.SendAsync(new HttpMethod(method), path, method == "GET" ? null : new { });
            Assert.Equal(status, response.StatusCode);
        }

        Assert.Empty(azuraCast.Calls);
        Assert.Equal(mails, host.Mail.Sent.Count);
    }

    [Fact]
    public async Task Progress_is_kept_and_links_are_only_confirmed_by_their_test()
    {
        await using var host = await StartAsync(new FakeAzuraCast());
        var (admin, _) = await host.AdminAsync();

        var start = await admin.JsonAsync(Path);
        Assert.Empty(start.GetProperty("done").EnumerateArray());
        Assert.False(start.GetProperty("completed").GetBoolean());
        Assert.Equal(1, start.GetProperty("admins").GetInt32());

        foreach (var step in new[] { "admin", "station", "theme" })
        {
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsync($"{Path}/steps/{step}", new { })).StatusCode);
        }

        foreach (var step in new[] { "azuracast", "mail", "none", "99", "inconnue" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync($"{Path}/steps/{step}", new { })).StatusCode);
        }

        // Reprise plus tard, depuis une autre session.
        var later = await host.SignInAsync("admin@example.test");
        Assert.Equal(["admin", "station", "theme"], Done(await later.JsonAsync(Path)));

        Assert.True((await ResultAsync(later, AzuraCastTest)).GetProperty("ok").GetBoolean());
        var mail = await ResultAsync(later, MailTest);
        Assert.True(mail.GetProperty("ok").GetBoolean());
        Assert.Equal("admin@example.test", mail.GetProperty("to").GetString());
        Assert.Equal("admin@example.test", host.Mail.Sent[^1].To);

        var end = await later.JsonAsync(Path);
        Assert.True(end.GetProperty("completed").GetBoolean());
        var audit = await later.JsonAsync("/api/audit");
        Assert.Contains("setup.link_tested", audit.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reminder_can_be_hidden_and_restored()
    {
        await using var host = await StartAsync(new FakeAzuraCast());
        var (admin, _) = await host.AdminAsync();

        foreach (var dismissed in new[] { true, false })
        {
            Assert.Equal(HttpStatusCode.NoContent,
                (await admin.PutAsync(Path + "/dismissed", new { dismissed })).StatusCode);
            Assert.Equal(dismissed, (await admin.JsonAsync(Path)).GetProperty("dismissed").GetBoolean());
        }
    }

    [Fact]
    public async Task Azuracast_test_only_reads_authenticated_routes()
    {
        var azuraCast = new FakeAzuraCast();
        await using var host = await StartAsync(azuraCast);
        var (admin, _) = await host.AdminAsync();

        await ResultAsync(admin, AzuraCastTest);

        Assert.Equal(
            [("GET", "/api/station/1/playlists", ApiKey), ("GET", "/api/station/1/portail/health", ApiKey)],
            azuraCast.Calls);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "azuracast_unauthorized")]
    [InlineData(HttpStatusCode.NotFound, "azuracast_not_found")]
    [InlineData(HttpStatusCode.Found, "azuracast_rejected")]
    [InlineData(null, "azuracast_unreachable")]
    public async Task Failed_azuracast_test_says_why_and_cancels_the_step(HttpStatusCode? status, string code)
    {
        var azuraCast = new FakeAzuraCast();
        await using var host = await StartAsync(azuraCast);
        var (admin, _) = await host.AdminAsync();
        await ResultAsync(admin, AzuraCastTest);
        Assert.Contains("azuracast", Done(await admin.JsonAsync(Path)));

        azuraCast.Status = status;
        var result = await ResultAsync(admin, AzuraCastTest);

        Assert.False(result.GetProperty("ok").GetBoolean());
        Assert.All(result.GetProperty("checks").EnumerateArray(),
            check => Assert.Equal(code, check.GetProperty("code").GetString()));
        Assert.DoesNotContain("azuracast", Done(await admin.JsonAsync(Path)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("ftp://azuracast.test")]
    public async Task Missing_or_unusable_azuracast_settings_call_nothing(string? address)
    {
        var azuraCast = new FakeAzuraCast();
        await using var host = await StartAsync(
            azuraCast, services => services.PostConfigure<AzuraCastOptions>(o => o.BaseUrl = address));
        var (admin, _) = await host.AdminAsync();

        var result = await ResultAsync(admin, AzuraCastTest);

        Assert.All(result.GetProperty("checks").EnumerateArray(),
            check => Assert.Equal("azuracast_not_configured", check.GetProperty("code").GetString()));
        Assert.Empty(azuraCast.Calls);
    }

    [Theory]
    [InlineData("auth", "smtp_auth")]
    [InlineData("tls", "smtp_tls")]
    [InlineData("io", "smtp_unreachable")]
    [InlineData("timeout", "smtp_timeout")]
    [InlineData("other", "smtp_failed")]
    public async Task Failed_mail_test_gives_a_code_and_never_the_server_message(string kind, string code)
    {
        const string Detail = "535 refus du compte compte-smtp-secret";
        var logs = new Recorder();
        Exception failure = kind switch
        {
            "auth" => new AuthenticationException(Detail),
            "tls" => new SslHandshakeException(Detail),
            "io" => new IOException(Detail),
            "timeout" => new TimeoutException(Detail),
            _ => new FormatException(Detail),
        };
        await using var host = await StartAsync(new FakeAzuraCast(), services =>
        {
            services.AddSingleton<IMailSender>(new FailingMail(failure));
            services.AddSingleton<ILoggerProvider>(logs);
        });
        var (admin, _) = await host.AdminAsync();

        var response = await admin.PostAsync(MailTest);
        var body = await response.Content.ReadAsStringAsync(Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains($"\"code\":\"{code}\"", body, StringComparison.Ordinal);
        Assert.DoesNotContain(SmtpUser, body, StringComparison.Ordinal);
        Assert.DoesNotContain(SmtpUser, string.Join('\n', logs.Lines), StringComparison.Ordinal);
    }

    [Fact]
    public async Task No_secret_reaches_the_browser_or_the_logs()
    {
        var logs = new Recorder();
        await using var host = await StartAsync(
            new FakeAzuraCast { Status = HttpStatusCode.Forbidden },
            services => services.AddSingleton<ILoggerProvider>(logs));
        var (admin, _) = await host.AdminAsync();

        var seen = new StringBuilder();
        foreach (var response in new[]
        {
            await admin.GetAsync(Path),
            await admin.PostAsync(AzuraCastTest),
            await admin.PostAsync(MailTest),
            await admin.GetAsync("/api/audit"),
        })
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            seen.Append(await response.Content.ReadAsStringAsync(Token));
        }

        seen.Append(string.Join('\n', logs.Lines));
        Assert.All(new[] { ApiKey, SmtpUser, SmtpPassword },
            secret => Assert.DoesNotContain(secret, seen.ToString(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Tests_are_limited_per_person()
    {
        await using var host = await StartAsync(new FakeAzuraCast());
        var (admin, _) = await host.AdminAsync();
        for (var i = 0; i < LoginThrottle.MaxPerAccount; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync(MailTest)).StatusCode);
        }

        var refused = await admin.PostAsync(AzuraCastTest);

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal("too_many_attempts", await PortalClient.CodeAsync(refused));
    }

    private static Task<PortalHost> StartAsync(FakeAzuraCast azuraCast, Action<IServiceCollection>? configure = null) =>
        PortalHost.StartAsync(configure: services =>
        {
            services.PostConfigure<AzuraCastOptions>(options => options.ApiKey = ApiKey);
            services.PostConfigure<MailOptions>(options =>
            {
                options.Security = SmtpSecurity.StartTls;
                options.User = SmtpUser;
                options.Password = SmtpPassword;
            });
            services.AddHttpClient<IAzuraCastClient, AzuraCastClient>()
                .ConfigurePrimaryHttpMessageHandler(() => azuraCast);
            services.AddHttpClient<IAzuraCastPluginClient, AzuraCastPluginClient>()
                .ConfigurePrimaryHttpMessageHandler(() => azuraCast);
            configure?.Invoke(services);
        });

    private static async Task<JsonElement> ResultAsync(PortalClient client, string path)
    {
        var response = await client.PostAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Token);
    }

    private static string[] Done(JsonElement state) =>
        [.. state.GetProperty("done").EnumerateArray().Select(step => step.GetString()!)];

    /// <summary>AzuraCast factice : répond avec <see cref="Status"/>, ou ne répond pas quand il est nul.</summary>
    private sealed class FakeAzuraCast : HttpMessageHandler
    {
        public HttpStatusCode? Status { get; set; } = HttpStatusCode.OK;

        public List<(string Method, string Path, string? Key)> Calls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            Calls.Add((request.Method.Method, path,
                request.Headers.TryGetValues("X-API-Key", out var keys) ? keys.Single() : null));
            if (Status is not { } status)
            {
                throw new HttpRequestException("injoignable");
            }

            var body = path.EndsWith("/health", StringComparison.Ordinal)
                ? """{"pluginVersion":"0.10.0","azuracastVersion":"0.24.3","planRevision":0,"capabilities":[]}"""
                : "[]";
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
        }

        // Partagé entre les clients : il ne doit pas être détruit avec l'un d'eux.
        protected override void Dispose(bool disposing)
        {
        }
    }

    private sealed class FailingMail(Exception failure) : IMailSender
    {
        public Task SendAsync(OutgoingMail mail, CancellationToken cancellationToken) => throw failure;
    }

    private sealed class Recorder : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Lines { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Lines.Enqueue($"{formatter(state, exception)} {exception}");

        public void Dispose()
        {
        }
    }
}
