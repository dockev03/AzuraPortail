using System.Reflection;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Infrastructure.AzuraCast;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Api.Tests;

public sealed class OnAirTitleTests
{
    [Fact]
    public async Task A_planned_sound_of_the_queue_is_named_to_supervision_only()
    {
        await using var host = await PortalHost.StartAsync(configure: services =>
        {
            services.AddSingleton(DispatchProxy.Create<IAzuraCastClient, Queue>());
            services.AddSingleton(DispatchProxy.Create<IAzuraCastPluginClient, Queue>());
        });
        var show = await host.AddShowAsync("Météo");
        await host.AddUserAsync("chronique@example.test", otp: false, new Grant(Role.Contributor, show));
        await host.AddUserAsync("resp@example.test", otp: true, new Grant(Role.StationManager, null));
        var contributor = await host.SignInAsync("chronique@example.test");
        var manager = await host.SignInAsync("resp@example.test");

        Assert.Equal(new[] { null, "Titre H24" }, await TitlesAsync(contributor));
        Assert.Equal(new[] { "Sujet à venir", "Titre H24" }, await TitlesAsync(manager));
    }

    private static async Task<string?[]> TitlesAsync(PortalClient client) =>
        [.. (await client.JsonAsync("/api/on-air")).GetProperty("upcoming").EnumerateArray()
            .Select(u => u.GetProperty("title").GetString())];

    /// <summary>Une file d'un son du plan puis d'un titre de la rotation.</summary>
    public class Queue : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var at = new DateTimeOffset(2026, 6, 10, 12, 5, 0, TimeSpan.Zero);
            var failure = new AzuraCastException(AzuraCastErrors.Unreachable, "Hors ligne.");
            return targetMethod!.Name switch
            {
                nameof(IAzuraCastClient.GetNowPlayingAsync) => Task.FromException<NowPlaying>(failure),
                nameof(IAzuraCastPluginClient.GetHealthAsync) => Task.FromException<PluginHealth>(failure),
                nameof(IAzuraCastPluginClient.GetQueueAsync) => Task.FromResult(new PluginQueue(
                [
                    new("Sujet à venir", "Météo", at, 30, Guid.Parse("11111111-1111-1111-1111-111111111111")),
                    new("Titre H24", "Artiste", at.AddMinutes(1), 180, null),
                ])),
                _ => throw new NotSupportedException(targetMethod.Name),
            };
        }
    }
}
