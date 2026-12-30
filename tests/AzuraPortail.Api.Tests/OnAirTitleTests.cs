using System.Reflection;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Music;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Recordings;
using AzuraPortail.Infrastructure.AzuraCast;
using Microsoft.EntityFrameworkCore;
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

    [Fact]
    public async Task During_a_prepared_show_the_next_sounds_come_from_its_list()
    {
        await using var host = await PortalHost.StartAsync(configure: services =>
        {
            services.AddSingleton(DispatchProxy.Create<IAzuraCastClient, Queue>());
            services.AddSingleton(DispatchProxy.Create<IAzuraCastPluginClient, Queue>());
        });
        await host.AddUserAsync("chronique@example.test", otp: false, new Grant(Role.Contributor, await host.AddShowAsync("Météo")));
        await host.AddUserAsync("resp@example.test", otp: true, new Grant(Role.StationManager, null));
        var contributor = await host.SignInAsync("chronique@example.test");
        var manager = await host.SignInAsync("resp@example.test");
        await host.WithDbAsync(async db =>
        {
            var now = host.Time.GetUtcNow();
            var user = await db.Users.FirstAsync(TestContext.Current.CancellationToken);
            var clock = new MusicClock { StationId = user.StationId, Name = "Journée" };
            var show = new PreparedShow
            {
                StationId = user.StationId,
                Date = new(2026, 6, 10),
                BlockKey = Guid.CreateVersion7(),
                ClockId = clock.Id,
                PreparedById = user.Id,
                StartsAt = now.AddMinutes(-1),
                EndsAt = now.AddMinutes(59),
                AirState = PreparedAirState.Open,
            };
            var item = new PlayoutItem
            {
                StationId = user.StationId,
                Source = PlayoutSource.Show,
                Label = "Journée",
                DueAt = show.StartsAt,
                WindowEnd = show.EndsAt,
                Mode = PlayoutMode.Soft,
                Priority = 30,
                Status = PlayoutStatus.Synced,
                PreparedShowId = show.Id,
            };
            item.Media.AddRange(new[] { "En cours", "Suivant", "Après" }.Select((title, position) =>
                new PlayoutItemMedia { Position = position, MediaRef = $"m{position}", Title = title, DurationMs = 200_000 }));
            db.AddRange(clock, show, item);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        });

        // La file de l'AutoDJ ne dit rien de l'émission : elle n'est pas montrée.
        Assert.Equal(new[] { "Suivant", "Après" }, await TitlesAsync(manager));
        Assert.Equal(new[] { "Suivant", "Après" }, await TitlesAsync(contributor));
    }

    [Fact]
    public async Task During_a_recorded_show_only_supervision_sees_the_names_of_the_parts()
    {
        await using var host = await PortalHost.StartAsync(configure: services =>
        {
            services.AddSingleton(DispatchProxy.Create<IAzuraCastClient, Queue>());
            services.AddSingleton(DispatchProxy.Create<IAzuraCastPluginClient, Queue>());
        });
        var showId = await host.AddShowAsync("Matinale");
        await host.AddUserAsync("chronique@example.test", otp: false, new Grant(Role.Contributor, await host.AddShowAsync("Météo")));
        await host.AddUserAsync("resp@example.test", otp: true, new Grant(Role.StationManager, null));
        var contributor = await host.SignInAsync("chronique@example.test");
        var manager = await host.SignInAsync("resp@example.test");
        await host.WithDbAsync(async db =>
        {
            var start = host.Time.GetUtcNow().AddMinutes(-1);
            var recording = new Recording
            {
                StationId = (await db.Users.FirstAsync(TestContext.Current.CancellationToken)).StationId,
                ShowId = showId,
                Date = new(2026, 6, 10),
                BlockKey = Guid.CreateVersion7(),
                Title = "Matinale",
                StartsAt = start,
                DurationMinutes = 60,
                AirState = PreparedAirState.Open,
            };
            var item = new PlayoutItem
            {
                StationId = recording.StationId,
                Source = PlayoutSource.Show,
                Label = "Matinale",
                DueAt = start,
                WindowEnd = start.AddHours(1),
                Mode = PlayoutMode.Soft,
                Priority = 30,
                Status = PlayoutStatus.Synced,
                RecordingId = recording.Id,
                Airing = new([], [start, start.AddMinutes(30), null], start.AddHours(1), []),
            };
            item.Media.AddRange(new[] { "Partie A", "Partie B", "Partie C" }.Select((title, position) =>
                new PlayoutItemMedia { Position = position, MediaRef = $"m{position}", Title = title, DurationMs = 1_800_000 }));
            db.AddRange(recording, item);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        });

        // Ni la file de l'AutoDJ, ni la partie en cours, ni celle qui ne passera pas.
        Assert.Equal(new[] { "Partie B" }, await TitlesAsync(manager));
        Assert.Equal(new string?[] { null }, await TitlesAsync(contributor));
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
