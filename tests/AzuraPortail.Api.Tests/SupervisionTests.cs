using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Core.Supervision;
using AzuraPortail.Infrastructure.Archive;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Supervision;
using AzuraPortail.StudioSimulator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace AzuraPortail.Api.Tests;

public sealed class SupervisionTests
{
    private const string StatePath = "/api/studio/v1/encoder/state";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly object _onAir = new
    {
        streaming = true,
        silence = false,
        clipping = false,
        lufs = -14.5,
        recording = true,
        standby = false,
        version = "2.0.0",
    };

    [Fact]
    public async Task Studio_switched_off_alerts_only_during_a_planned_live_then_says_it_is_back()
    {
        await using var test = await Test.StartAsync();
        var studio = await test.PairAsync("antenna_live");
        await studio.HelloAsync(Token);

        // Hors direct : hors ligne, sans alerte.
        await test.RunAsync(minutes: 30);
        Assert.Equal(("offline", false), await test.ComponentAsync(Components.AntennaLive));
        Assert.Empty(await test.NotificationsAsync());

        // Direct du mercredi 14 h à Paris, 12 h UTC, une semaine plus tard.
        await test.PublishLiveAsync("wednesday", "14:00:00");
        test.Host.Time.Now = new(2026, 6, 17, 12, 0, 0, TimeSpan.Zero);
        await test.RunAsync(minutes: 0);
        await test.RunAsync(minutes: 1);
        Assert.Empty(await test.NotificationsAsync("supervision.component_down"));
        await test.RunAsync(minutes: 1);
        await test.RunAsync(minutes: 1);

        var alert = Assert.Single(await test.NotificationsAsync("supervision.component_down"));
        Assert.Contains("AntennaLive", alert, StringComparison.Ordinal);
        // Une semaine sans contrôle entre les deux : signalée elle aussi.
        Assert.Single(await test.NotificationsAsync("supervision.stopped"));

        await studio.HelloAsync(Token);
        await test.RunAsync(minutes: 0);
        Assert.Single(await test.NotificationsAsync("supervision.component_recovered"));
    }

    [Fact]
    public async Task Live_stays_at_station_time_after_the_clocks_change()
    {
        await using var test = await Test.StartAsync();
        await test.PairAsync("antenna_live");
        await test.PublishLiveAsync("wednesday", "14:00:00");

        // Après le passage à l'heure d'hiver, 14 h à Paris vaut 13 h UTC.
        test.Host.Time.Now = new(2026, 11, 4, 12, 30, 0, TimeSpan.Zero);
        await test.RunAsync(minutes: 0);
        await test.RunAsync(minutes: 3);
        Assert.Empty(await test.NotificationsAsync("supervision.component_down"));

        test.Host.Time.Now = new(2026, 11, 4, 13, 0, 0, TimeSpan.Zero);
        await test.RunAsync(minutes: 0);
        await test.RunAsync(minutes: 2);
        Assert.Single(await test.NotificationsAsync("supervision.component_down"));
    }

    [Fact]
    public async Task Unreachable_azuracast_sends_one_alert_and_covers_the_plugin()
    {
        await using var test = await Test.StartAsync();
        test.AzuraCast.Down = test.Plugin.Down = true;

        for (var run = 0; run < 12; run++)
        {
            await test.RunAsync(minutes: 1);
        }

        var alert = Assert.Single(await test.NotificationsAsync("supervision.component_down"));
        Assert.StartsWith("AzuraCast", alert, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Settings_that_erase_the_audience_alert_and_a_silent_plugin_changes_nothing()
    {
        await using var test = await Test.StartAsync();
        test.Plugin.Audience = new("no_ip", 60);
        await test.RunAsync(minutes: 0);
        await test.RunAsync(minutes: 4);
        await test.RunAsync(minutes: 1);

        Assert.Contains("analytics", Assert.Single(await test.NotificationsAsync("supervision.component_down")),
            StringComparison.Ordinal);

        test.Plugin.Down = true;
        await test.RunAsync(minutes: 1);
        Assert.Equal(("down", true), await test.ComponentAsync(Components.Audience));

        test.Plugin.Down = false;
        test.Plugin.Audience = new(PluginAudienceSettings.All, 60);
        await test.RunAsync(minutes: 1);
        Assert.Contains("Historique", Assert.Single(await test.NotificationsAsync("supervision.component_recovered")),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Full_disk_alerts_and_recovers()
    {
        await using var test = await Test.StartAsync();
        test.Disk.Free = 10;

        await test.RunAsync(minutes: 0);
        await test.RunAsync(minutes: 4);
        await test.RunAsync(minutes: 1);
        test.Disk.Free = 50;
        await test.RunAsync(minutes: 1);

        Assert.Contains("90 %", Assert.Single(await test.NotificationsAsync("storage.disk_almost_full")),
            StringComparison.Ordinal);
        Assert.Single(await test.NotificationsAsync("supervision.component_recovered"));
    }

    [Fact]
    public async Task Encoder_state_is_kept_and_shown_to_supervisors()
    {
        await using var test = await Test.StartAsync();
        var (client, _) = await test.RawAsync("encoder");

        var sent = await client.PutAsJsonAsync(StatePath, _onAir, Token);
        await test.RunAsync(minutes: 0);

        Assert.Equal(HttpStatusCode.NoContent, sent.StatusCode);
        Assert.Equal(("ok", false), await test.ComponentAsync(Components.Encoder));
        var supervision = (await test.Admin.JsonAsync("/api/on-air")).GetProperty("supervision");
        var encoder = Assert.Single(supervision.GetProperty("encoders").EnumerateArray());
        Assert.Equal(-14.5, encoder.GetProperty("lufs").GetDouble());
        Assert.True(encoder.GetProperty("online").GetBoolean());
    }

    [Fact]
    public async Task Encoder_state_is_for_encoders_only_and_must_be_complete()
    {
        await using var test = await Test.StartAsync();
        var (antennaLive, _) = await test.RawAsync("antenna_live");
        var (encoder, _) = await test.RawAsync("encoder");

        var forbidden = await antennaLive.PutAsJsonAsync(StatePath, _onAir, Token);
        var anonymous = await test.Host.Server.CreateClient().PutAsJsonAsync(StatePath, _onAir, Token);
        var partial = await encoder.PutAsJsonAsync(StatePath, new { streaming = true }, Token);
        var absurd = await encoder.PutAsJsonAsync(
            StatePath,
            new
            {
                streaming = true,
                silence = false,
                clipping = false,
                lufs = 500,
                recording = false,
                standby = false,
                version = "1",
            },
            Token);
        var mute = await encoder.PutAsJsonAsync(
            StatePath,
            new
            {
                streaming = false,
                silence = true,
                clipping = false,
                lufs = (double?)null,
                recording = false,
                standby = true,
                version = "1",
            },
            Token);

        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, partial.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, absurd.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, mute.StatusCode);
    }

    [Fact]
    public async Task Worker_health_fails_when_supervision_stops()
    {
        await using var test = await Test.StartAsync();
        var client = test.Host.Client();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/health/worker")).StatusCode);
        await test.RunAsync(minutes: 0);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/worker")).StatusCode);
        test.Host.Time.Now += TimeSpan.FromMinutes(6);
        var stopped = await client.GetAsync("/health/worker");

        Assert.Equal("worker_stopped", await PortalClient.CodeAsync(stopped));
    }

    private sealed class Test : IAsyncDisposable
    {
        private Test(PortalHost host, PortalClient admin, Fakes fakes) =>
            (Host, Admin, AzuraCast, Plugin, Disk) = (host, admin, fakes.AzuraCast, fakes.Plugin, fakes.Disk);

        public PortalHost Host { get; }

        public PortalClient Admin { get; }

        public Switch AzuraCast { get; }

        public Switch Plugin { get; }

        public FakeDisk Disk { get; }

        public static async Task<Test> StartAsync()
        {
            var azuraCast = DispatchProxy.Create<IAzuraCastClient, Switch>();
            var plugin = DispatchProxy.Create<IAzuraCastPluginClient, Switch>();
            var fakes = new Fakes((Switch)azuraCast, (Switch)plugin, new FakeDisk());
            var host = await PortalHost.StartAsync(configure: services =>
            {
                services.AddSingleton(azuraCast);
                services.AddSingleton(plugin);
                services.AddSingleton<AudioStorage>(p =>
                    new FakeAudio(p.GetRequiredService<IOptions<AudioOptions>>(), fakes.Disk));
                services.AddSingleton<ArchiveStorage>(p =>
                    new FakeArchive(p.GetRequiredService<IOptions<ArchiveOptions>>(), fakes.Disk));
            });
            var (admin, _) = await host.AdminAsync();
            return new(host, admin, fakes);
        }

        public async Task<(HttpClient Client, Guid Id)> RawAsync(string kind)
        {
            var (code, id) = await CreateAsync(kind);
            var http = Host.Server.CreateClient();
            var pairing = await new StudioClient(Host.Server.CreateClient()).PairAsync(code, "1", Token);
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pairing.Token);
            return (http, id);
        }

        public async Task<StudioClient> PairAsync(string kind)
        {
            var (code, _) = await CreateAsync(kind);
            var studio = new StudioClient(Host.Server.CreateClient());
            await studio.PairAsync(code, "1", Token);
            return studio;
        }

        private async Task<(string Code, Guid Id)> CreateAsync(string kind)
        {
            // L'ajout d'un appareil demande un code récent : un admin neuf à chaque fois serait plus long.
            var response = await Admin.PostAsync("/api/devices", new { name = $"Appareil {kind}", kind });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(Token);
            return (body.GetProperty("code").GetString()!, body.GetProperty("id").GetGuid());
        }

        public async Task PublishLiveAsync(string day, string time)
        {
            var show = await Host.AddShowAsync("Matinale");
            var draft = await Admin.JsonAsync("/api/schedule/draft");
            var saved = await Admin.PutAsync("/api/schedule/draft", new
            {
                versionId = draft.GetProperty("versionId"),
                revision = draft.GetProperty("revision"),
                slots = new[]
                {
                    new { key = Guid.NewGuid(), day, time, durationMinutes = 60, kind = ScheduleKind.Live, showId = show },
                },
                exceptions = Array.Empty<object>(),
            });
            var body = await saved.Content.ReadFromJsonAsync<JsonElement>(Token);
            var published = await Admin.PostAsync("/api/schedule/draft/publish", new
            {
                versionId = body.GetProperty("versionId"),
                revision = body.GetProperty("revision"),
                confirmGaps = true,
            });
            Assert.True(published.IsSuccessStatusCode);
        }

        /// <summary>Avance l'heure, puis fait un contrôle.</summary>
        public async Task RunAsync(int minutes)
        {
            Host.Time.Now += TimeSpan.FromMinutes(minutes);
            await using var scope = Host.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredKeyedService<IJobHandler>(SupervisionWatcher.Type)
                .HandleAsync(new Job { Type = SupervisionWatcher.Type, Payload = "{}" }, Token);
        }

        public async Task<(string Status, bool Alerted)> ComponentAsync(string component)
        {
            ComponentState? state = null;
            await Host.WithDbAsync(async db => state = await db.ComponentStates.AsNoTracking()
                .SingleAsync(s => s.Component == component, Token));
            return (state!.Status, state.AlertedAt is not null);
        }

        /// <summary>Texte « titre | données » des notifications de supervision.</summary>
        public async Task<List<string>> NotificationsAsync(string? type = null)
        {
            List<string> found = [];
            await Host.WithDbAsync(async db => found = (await db.Notifications.AsNoTracking()
                    .Where(n => type == null
                        ? n.Type.StartsWith("supervision.") || n.Type.StartsWith("storage.")
                        : n.Type == type)
                    .ToListAsync(Token))
                .Select(n => Describe(n.Data))
                .ToList());
            return found;
        }

        private static string Describe(string data)
        {
            var values = JsonSerializer.Deserialize<Dictionary<string, string>>(data)!;
            return string.Join(" | ", new[] { "component", "reason", "percent" }
                .Where(values.ContainsKey)
                .Select(key => key == "percent" ? $"{values[key]} %" : values[key]));
        }

        public ValueTask DisposeAsync() => Host.DisposeAsync();
    }

    private sealed record Fakes(Switch AzuraCast, Switch Plugin, FakeDisk Disk);

    private sealed class FakeDisk
    {
        public long Free { get; set; } = 50;
    }

    private sealed class FakeAudio(IOptions<AudioOptions> options, FakeDisk disk) : AudioStorage(options)
    {
        public override DiskSpace Space() => new(100, disk.Free);
    }

    private sealed class FakeArchive(IOptions<ArchiveOptions> options, FakeDisk disk) : ArchiveStorage(options)
    {
        public override DiskSpace Space() => new(100, disk.Free);
    }

    /// <summary>AzuraCast ou le plugin : répondent, ou pas. La file reste toujours illisible.</summary>
    public class Switch : DispatchProxy
    {
        public bool Down { get; set; }

        public PluginAudienceSettings? Audience { get; set; } = new(PluginAudienceSettings.All, 60);

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var failure = new AzuraCastException(AzuraCastErrors.Unreachable, "Hors ligne.");
            return targetMethod!.Name switch
            {
                nameof(IAzuraCastClient.GetNowPlayingAsync) => Down
                    ? Task.FromException<NowPlaying>(failure)
                    : Task.FromResult(OnAir()),
                nameof(IAzuraCastPluginClient.GetHealthAsync) => Down
                    ? Task.FromException<PluginHealth>(failure)
                    : Task.FromResult(new PluginHealth("0.8.0", "0.24.3", 0, [], Audience: Audience)),
                nameof(IAzuraCastPluginClient.GetQueueAsync) => Task.FromException<PluginQueue>(failure),
                _ => throw new NotSupportedException(targetMethod.Name),
            };
        }

        private static NowPlaying OnAir() => JsonSerializer.Deserialize<NowPlaying>(
            """{"is_online":true,"live":{"is_live":false},"listeners":{"current":0}}""",
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })!;
    }
}
