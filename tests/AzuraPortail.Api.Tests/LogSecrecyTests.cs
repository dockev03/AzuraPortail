using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Infrastructure.Accounts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace AzuraPortail.Api.Tests;

public sealed class LogSecrecyTests
{
    /// <summary>Réglage des journaux livré en production : aucun secret n'y passe.</summary>
    [Fact]
    public async Task Production_logs_carry_no_secret()
    {
        var logs = new Recorder();
        await using var host = await PortalHost.StartAsync(
            environment: "Production",
            configure: services => services.AddSingleton<ILoggerProvider>(logs));
        var (admin, _) = await host.AdminAsync();
        var secrets = new List<string> { PortalHost.Password, admin.Csrf!, admin.Cookie!.Split('=', 2)[1] };
        secrets.Add(Convert.ToBase64String(host.Phones["admin@example.test"].Secret));

        var invited = await JsonAsync(await admin.PostAsync("/api/users",
            new { email = "nouveau@example.test", name = "Nouveau", roles = Array.Empty<object>() }));
        secrets.Add(invited.GetProperty("link").GetString()!.Split('#')[1]);
        var key = await JsonAsync(await admin.PostAsync("/api/api-keys", new { name = "facturation" }));
        secrets.Add(key.GetProperty("key").GetString()!);
        var device = await JsonAsync(await admin.PostAsync("/api/devices",
            new { name = "Studio", kind = "antennalive" }));
        secrets.Add(device.GetProperty("code").GetString()!);
        var feed = await JsonAsync(await admin.PostAsync("/api/calendar-feed", new { }));
        var url = new Uri(feed.GetProperty("url").GetString()!);
        secrets.Add(url.Segments[^1].Replace(".ics", string.Empty, StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.OK, (await host.Client().GetAsync(url.PathAndQuery)).StatusCode);
        await host.RunJobsAsync();

        Assert.NotEmpty(logs.Lines);
        var written = string.Join('\n', logs.Lines);
        Assert.All(secrets, secret =>
        {
            Assert.NotEmpty(secret);
            Assert.DoesNotContain(secret, written, StringComparison.Ordinal);
        });
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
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
