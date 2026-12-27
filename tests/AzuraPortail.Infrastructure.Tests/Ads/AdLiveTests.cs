using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Devices;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Plays;
using AzuraPortail.Infrastructure.Ads;
using AzuraPortail.Infrastructure.Devices;
using AzuraPortail.Infrastructure.Playout;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests.Ads;

/// <summary>Écrans pendant les directs (PUB-07) : un seul détenteur, le studio ou le H24 (ADR-46).</summary>
public sealed partial class AdBroadcastTests
{
    [Fact]
    public async Task Two_hour_outage_during_a_live_airs_each_screen_once_without_any_make_good()
    {
        await using var test = await Test.StartAsync();
        var first = await test.ScreenAsync(new(14, 40));
        var second = await test.ScreenAsync(new(15, 20));
        var night = await test.ScreenAsync(new(20, 0));
        var id = await test.CampaignAsync(airings: 3);
        await test.PlaceAndSendAsync();
        Assert.Equal(3, await test.CountAsync(id));
        await test.TakeAirAsync();
        var early = new[] { await test.ItemAsync(first), await test.ItemAsync(second) };
        Assert.All(early, i => Assert.NotNull(i.StudioHeldAt));
        Assert.Null((await test.ItemAsync(night)).StudioHeldAt); // Au-delà de 4 h.

        // Coupure de 12:05 à 14:05 : AzuraCast perd le direct et reprend seul.
        test.SetNow(At(12, 5));
        test.Simulator.Station.Write(s => s.SetLive(false, ""));
        foreach (var minute in (int[])[6, 45, 85, 124])
        {
            test.SetNow(At(12, 0).AddMinutes(minute));
            await test.HandleAsync(LiveMonitor.Type);
            await test.HandleAsync(StudioHandover.Type);
            await test.SettleAsync();
            await test.PlaceAndSendAsync();
        }

        Assert.NotNull(await test.WithDbAsync(db => db.LiveSessions.Select(s => s.EndedAt).SingleAsync(Token)));
        Assert.Equal(0, await test.PlanPlaysAsync(PlayOrigin.H24));
        Assert.All(early, i => Assert.Equal(PlayoutStatus.Synced, i.Status));
        Assert.All(new[] { await test.BreakAsync(first), await test.BreakAsync(second) }, b =>
            Assert.Equal(AdPlacementStatus.Planned, Assert.Single(b.Placements).Status));

        // Retour : tant qu'il reste des passages à envoyer, rien n'est jugé manqué. Chacun part deux fois.
        await test.StateAsync(live: true, pending: 6);
        await test.SettleAsync();
        await test.AirInStudioAsync(first, At(12, 41));
        await test.AirInStudioAsync(second, At(13, 21));
        await test.StateAsync(live: true);
        await test.SettleAsync();
        await test.PlaceAndSendAsync();

        Assert.All(new[] { await test.BreakAsync(first), await test.BreakAsync(second) }, b =>
            Assert.Equal((AdPlacementStatus.Aired, 30_000), (b.Placements[0].Status, b.Placements[0].PlayedMs)));
        Assert.Equal(6, await test.PlanPlaysAsync(PlayOrigin.Studio));
        Assert.Equal(3, await test.CountAsync(id));

        // Antenne rendue : l'écran du soir passe en H24.
        await test.StateAsync(live: false);
        await test.HandleAsync(PlanPusher.Type);
        await test.PlayUntilAsync(At(18, 20));
        Assert.Equal(AdPlacementStatus.Aired, Assert.Single((await test.BreakAsync(night)).Placements).Status);
        Assert.Equal(6, await test.PlanPlaysAsync(PlayOrigin.Studio));
    }

    [Fact]
    public async Task A_screen_already_started_by_the_h24_is_never_given_to_the_studio()
    {
        await using var test = await Test.StartAsync();
        var screen = await test.ScreenAsync(new(14, 40));
        await test.CampaignAsync(airings: 1);
        await test.PlaceAndSendAsync();
        test.SetNow(At(12, 43));
        test.Simulator.Station.Write(_ => { }); // Le simulateur avance : premier son à l'antenne.

        await test.TakeAirAsync();

        Assert.Null((await test.ItemAsync(screen)).StudioHeldAt);
        Assert.DoesNotContain((await test.StudioPlanAsync()).Items, i => i.Air == StudioAir.Studio);
    }

    [Fact]
    public async Task Without_an_answer_from_the_plugin_the_screen_stays_with_the_h24()
    {
        await using var test = await Test.StartAsync();
        var screen = await test.ScreenAsync(new(14, 40));
        await test.CampaignAsync(airings: 1);
        await test.PlaceAndSendAsync();

        test.Simulator.Failure.Status = 503;
        await test.TakeAirAsync();
        Assert.Equal(StudioAir.H24, Assert.Single((await test.StudioPlanAsync()).Items).Air);

        test.Simulator.Failure.Status = null;
        await test.HandleAsync(StudioHandover.Type);
        Assert.NotNull((await test.ItemAsync(screen)).StudioHeldAt);
        Assert.Equal(StudioAir.Studio, Assert.Single((await test.StudioPlanAsync()).Items).Air);
    }

    [Fact]
    public async Task At_the_end_of_a_live_only_what_the_studio_did_not_start_goes_back_to_the_h24()
    {
        await using var test = await Test.StartAsync();
        var played = await test.ScreenAsync(new(14, 40));
        var left = await test.ScreenAsync(new(14, 45));
        await test.CampaignAsync(airings: 2);
        await test.PlaceAndSendAsync();
        await test.TakeAirAsync();
        test.SetNow(At(12, 46));

        // Il reste des passages à envoyer : rien ne revient encore.
        await test.StateAsync(live: false, pending: 1);
        Assert.NotNull((await test.ItemAsync(left)).StudioHeldAt);

        // Passage reçu, pas encore jugé : l'écran ne doit pas repartir.
        await test.AirInStudioAsync(played, At(12, 41));
        test.Simulator.Station.Write(s => s.SetLive(false, ""));
        await test.StateAsync(live: false);
        await test.HandleAsync(PlanPusher.Type);
        Assert.All(new[] { await test.ItemAsync(played), await test.ItemAsync(left) }, i => Assert.Null(i.StudioHeldAt));

        await test.PlayUntilAsync(At(12, 59));
        var h24 = await test.WithDbAsync(db => db.Plays.Where(p => p.Origin == PlayOrigin.H24 && p.PlanItemId != null)
            .Select(p => p.PlanItemId!.Value).Distinct().ToListAsync(Token));
        Assert.Equal([(await test.ItemAsync(left)).Id], h24);
        Assert.All(new[] { await test.BreakAsync(played), await test.BreakAsync(left) }, b =>
            Assert.Equal(AdPlacementStatus.Aired, Assert.Single(b.Placements).Status));
    }

    [Fact]
    public async Task A_silent_studio_is_waited_for_a_day_then_a_late_proof_still_corrects()
    {
        await using var test = await Test.StartAsync();
        var screen = await test.ScreenAsync(new(14, 40));
        await test.CampaignAsync(airings: 1);
        await test.PlaceAndSendAsync();
        await test.TakeAirAsync();
        test.SetNow(At(12, 5));
        test.Simulator.Station.Write(s => s.SetLive(false, ""));
        await test.HandleAsync(LiveMonitor.Type);

        // Fenêtre 12:55, trois sons de 30 s, 15 min de marge : jugeable à 13:11:30, le lendemain sans le studio.
        test.SetNow(At(13, 11, 29).AddDays(1));
        await test.SettleAsync();
        Assert.Equal(AdPlacementStatus.Planned, Assert.Single((await test.BreakAsync(screen)).Placements).Status);
        test.SetNow(At(13, 11, 30).AddDays(1));
        await test.SettleAsync();
        Assert.Equal(AdPlacementStatus.Missed, Assert.Single((await test.BreakAsync(screen)).Placements).Status);

        test.SetNow(At(15, 0).AddDays(1));
        await test.AirInStudioAsync(screen, At(12, 41));
        await test.SettleAsync();
        Assert.Equal(AdPlacementStatus.Aired, Assert.Single((await test.BreakAsync(screen)).Placements).Status);
    }

    [Fact]
    public async Task A_revoked_studio_gives_its_screens_back()
    {
        await using var test = await Test.StartAsync();
        var screen = await test.ScreenAsync(new(14, 40));
        await test.CampaignAsync(airings: 1);
        await test.PlaceAndSendAsync();
        await test.TakeAirAsync();
        test.Simulator.Station.Write(s => s.SetLive(false, ""));
        await test.WithDbAsync(db => db.Devices.ExecuteUpdateAsync(
            set => set.SetProperty(d => d.RevokedAt, At(12, 1)), Token));

        await test.HandleAsync(StudioHandover.Type);
        await test.HandleAsync(PlanPusher.Type);
        await test.PlayUntilAsync(At(12, 50));

        Assert.Equal(AdPlacementStatus.Aired, Assert.Single((await test.BreakAsync(screen)).Placements).Status);
    }

    [Fact]
    public async Task A_screen_held_by_the_studio_changes_only_while_the_studio_can_hear_it()
    {
        await using var test = await Test.StartAsync();
        var screen = await test.ScreenAsync(new(14, 40));
        var paused = await test.CampaignAsync(airings: 1);
        var refused = await test.CampaignAsync(airings: 1);
        await test.PlaceAndSendAsync();
        await test.TakeAirAsync();

        // Le studio écoute : le spot retiré quitte son plan, l'écran lui reste confié.
        await test.ChangeAsync<Campaign>(paused, c => c.Status = CampaignStatus.Paused);
        await test.PlaceAndSendAsync();
        var item = await test.ItemAsync(screen);
        Assert.Equal(3, item.Media.Count);
        Assert.NotNull(item.StudioHeldAt);

        // Studio muet : il jouera ce qu'il a déjà. Le plan garde ce contenu, et la preuve compte.
        test.SetNow(At(12, 5)); // Hors du gel de 30 min.
        await test.ChangeAsync<Campaign>(refused, c => c.Status = CampaignStatus.Paused);
        await test.PlaceAndSendAsync();
        Assert.Equal(3, (await test.ItemAsync(screen)).Media.Count);
        test.SetNow(At(12, 39));
        await test.PlaceAndSendAsync();
        Assert.NotNull((await test.BreakAsync(screen)).LockedAt);

        test.SetNow(At(12, 50));
        await test.AirInStudioAsync(screen, At(12, 41));
        await test.StateAsync(live: true);
        await test.SettleAsync();
        Assert.Equal(AdPlacementStatus.Aired,
            (await test.BreakAsync(screen)).Placements.Single(p => p.CampaignId == refused).Status);
    }

    [Fact]
    public async Task A_locked_screen_the_studio_did_not_play_is_missed_rather_than_aired_with_a_paused_spot()
    {
        await using var test = await Test.StartAsync();
        var screen = await test.ScreenAsync(new(14, 40));
        var paused = await test.CampaignAsync(airings: 1);
        await test.PlaceAndSendAsync();
        await test.TakeAirAsync();
        test.SetNow(At(12, 41));
        await test.ChangeAsync<Campaign>(paused, c => c.Status = CampaignStatus.Paused);
        await test.PlaceAndSendAsync();
        Assert.NotNull((await test.BreakAsync(screen)).LockedAt);

        test.Simulator.Station.Write(s => s.SetLive(false, ""));
        await test.StateAsync(live: false);
        await test.PlaceAndSendAsync();
        await test.PlayUntilAsync(At(13, 15));

        Assert.Equal(0, await test.PlanPlaysAsync(PlayOrigin.H24));
        Assert.Equal(AdPlacementStatus.Missed, Assert.Single((await test.BreakAsync(screen)).Placements).Status);
    }

    [Fact]
    public async Task Taking_the_air_asks_for_the_handover_once()
    {
        await using var test = await Test.StartAsync();
        await test.StateAsync(live: false);
        await test.StateAsync(live: true);
        await test.StateAsync(live: true);

        Assert.Equal(1, await test.WithDbAsync(db => db.Jobs.CountAsync(j => j.Type == StudioHandover.Type, Token)));
    }

    private sealed partial class Test
    {
        /// <summary>AntennaLive associé prend l'antenne, vu aussi par AzuraCast.</summary>
        public async Task TakeAirAsync()
        {
            await WithDbAsync(db =>
            {
                db.Devices.Add(new Device
                {
                    StationId = _station,
                    Name = "Studio",
                    Kind = DeviceKind.AntennaLive,
                    PairedAt = _host.Time.Now,
                });
                return db.SaveChangesAsync(Token);
            });
            Simulator.Station.Write(s => s.SetLive(true, "Studio"));
            await StateAsync(live: true);
            await HandleAsync(StudioHandover.Type);
            await HandleAsync(PlanPusher.Type);
        }

        public Task StateAsync(bool live, int pending = 0) => _host.WithScopeAsync(async services =>
        {
            await services.GetRequiredService<StudioJournal>().ReportAsync(
                _station, live, pending, 0, 0, [], new StudioDesk(false, null, null), Token);
            return 0;
        });

        /// <summary>Tous les sons de l'écran, l'un après l'autre, chacun envoyé deux fois.</summary>
        public async Task AirInStudioAsync(Guid screen, DateTimeOffset startedAt)
        {
            var item = await ItemAsync(screen);
            foreach (var media in item.Media)
            {
                var play = new StudioPlay(
                    startedAt, startedAt.AddMilliseconds(media.DurationMs), item.Id, media.AudioVersionId, media.Position,
                    null, null, null, "deck_a");
                var eventId = Guid.NewGuid();
                for (var sent = 0; sent < 2; sent++)
                {
                    Assert.Equal(StudioPlayResult.Stored, await _host.WithScopeAsync(services => services
                        .GetRequiredService<StudioJournal>().StoreAsync(_station, "Studio", eventId, play, Token)));
                }

                startedAt = play.EndedAt;
            }
        }

        public async Task<PlayoutItem> ItemAsync(Guid screen)
        {
            var id = (await BreakAsync(screen)).PlayoutItemId;
            return (await ItemsAsync()).Single(i => i.Id == id);
        }

        public Task<int> PlanPlaysAsync(string origin) => WithDbAsync(db =>
            db.Plays.CountAsync(p => p.PlanItemId != null && p.Origin == origin, Token));

        public async Task<StudioPlanView> StudioPlanAsync()
        {
            await WithDbAsync(db => db.AudioVersions.ExecuteUpdateAsync(
                set => set.SetProperty(v => v.Sha256, new string('0', 64)), Token));
            return await _host.WithScopeAsync(services =>
                services.GetRequiredService<StudioPlan>().ReadAsync(_station, 48, Token));
        }
    }
}
