using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Time;
using Xunit;

namespace AzuraPortail.Core.Tests.Ads;

public sealed class PlacementEngineTests
{
    private const int Every = 0b111_1111;

    /// <summary>Lundi.</summary>
    private static readonly DateOnly Monday = new(2026, 6, 1);

    private static readonly StationClock Clock = StationClock.TryCreate("Europe/Paris", TimeProvider.System)!;

    private static readonly Dictionary<string, IReadOnlyList<DayWindow>> Rules =
        AdSector.All.ToDictionary(s => s, AdSectorDefaults.Forbidden);

    private static Guid Id(int n) => new(n, 0, 0, [0, 0, 0, 0, 0, 0, 0, (byte)(n * 37)]);

    private static PlacementSpot Spot(int id, int seconds = 30, int weight = 1, DateOnly? until = null) =>
        new(Id(1000 + id), seconds * 1000, weight, null, until);

    private static PlacementCampaign Campaign(
        int id, int airings, string sector = "other", int? advertiser = null, int priority = 3, int days = 7,
        PlacementWindow[]? windows = null, PlacementSpot[]? spots = null, int already = 0) => new(
            Id(id), Id(100 + (advertiser ?? id)), sector, Monday, Monday.AddDays(days - 1), airings, priority,
            windows ?? [new(new DayWindow(Every, TimeOnly.MinValue, TimeOnly.MinValue), 1)],
            spots ?? [Spot(id)], already);

    private static PlacementBreak Break(int day, int hour, int seconds = 60, int minute = 0)
    {
        var date = Monday.AddDays(day);
        var time = new TimeOnly(hour, minute);
        return new(Id(5000 + (hour * 60) + minute), date, time, Clock.Resolve(date, time).Utc,
            TimeSpan.FromMinutes(5), TimeSpan.FromSeconds(seconds + 10), seconds * 1000);
    }

    private static List<PlacementBreak> Week(int seconds, params int[] hours) =>
        [.. Enumerable.Range(0, 7).SelectMany(day => hours.Select(hour => Break(day, hour, seconds)))];

    private static PlacementResult Run(IEnumerable<PlacementBreak> breaks, params PlacementCampaign[] campaigns) =>
        PlacementEngine.Run(new(Monday, Monday.AddDays(27), [.. breaks], campaigns, Rules), Clock);

    private static int Count(PlacementResult result, int campaign) =>
        result.Placed.Count(p => p.CampaignId == Id(campaign));

    private static PlacementShortfall Shortfall(PlacementResult result, int campaign) =>
        result.Shortfalls.Single(s => s.CampaignId == Id(campaign));

    [Fact]
    public void Competitors_never_share_a_screen_but_two_others_do()
    {
        var rivals = Run([Break(0, 8)], Campaign(1, 1, "health", days: 1), Campaign(2, 1, "health", days: 1));
        Assert.Single(rivals.Placed);
        Assert.Equal(1, Assert.Single(rivals.Shortfalls).Reasons[PlacementReason.Competitor]);

        Assert.Equal(2, Run([Break(0, 8)], Campaign(1, 1, days: 1), Campaign(2, 1, days: 1)).Placed.Count);
        Assert.Equal(2, Run([Break(0, 8)], Campaign(1, 1, "health", days: 1), Campaign(2, 1, "credit", days: 1))
            .Placed.Count);
    }

    [Fact]
    public void An_advertiser_airs_once_per_screen()
    {
        var same = Run([Break(0, 8)], Campaign(1, 1, days: 1), Campaign(2, 1, advertiser: 1, days: 1));
        Assert.Single(same.Placed);
        Assert.Equal(1, Assert.Single(same.Shortfalls).Reasons[PlacementReason.Advertiser]);

        var twice = Run([Break(0, 8)], Campaign(1, 2, days: 1));
        Assert.Single(twice.Placed);
        Assert.Equal(1, Shortfall(twice, 1).Missing);
        Assert.Equal(1, Shortfall(twice, 1).Reasons[PlacementReason.Used]);
    }

    [Fact]
    public void Screen_duration_is_never_exceeded()
    {
        var result = Run([Break(0, 8, 60)],
            Campaign(1, 1, days: 1), Campaign(2, 1, days: 1), Campaign(3, 1, days: 1));
        Assert.Equal(60_000, result.Placed.Sum(p => p.DurationMs));
        Assert.Equal([0, 1], result.Placed.Select(p => p.Position).Order());
        Assert.Equal(1, Assert.Single(result.Shortfalls).Reasons[PlacementReason.Full]);

        var tooLong = Run([Break(0, 8, 20)], Campaign(1, 1, days: 1));
        Assert.Empty(tooLong.Placed);
        Assert.Equal(1, Shortfall(tooLong, 1).Reasons[PlacementReason.TooLong]);
    }

    [Fact]
    public void Period_window_sector_and_spot_validity_are_respected()
    {
        // Alcool : 18h est interdit chaque jour, 8h le mercredi seulement.
        var wine = Run(Week(60, 8, 18), Campaign(1, 14, "alcohol"));
        Assert.Equal(6, wine.Placed.Count);
        Assert.DoesNotContain(wine.Placed, p => p.Date == Monday.AddDays(2));
        Assert.Equal(8, Shortfall(wine, 1).Reasons[PlacementReason.Sector]);

        var mondays = new PlacementWindow(
            new DayWindow(1 << (int)DayOfWeek.Monday, new TimeOnly(7, 0), new TimeOnly(9, 0)), 1);
        var narrow = Run(Week(60, 8, 9), Campaign(1, 5, windows: [mondays]));
        Assert.Equal(Monday, Assert.Single(narrow.Placed).Date);
        Assert.Equal(13, Shortfall(narrow, 1).Reasons[PlacementReason.Window]);

        var shortLived = Run(Week(60, 8), Campaign(1, 7, spots: [Spot(1, until: Monday.AddDays(1))]));
        Assert.Equal(2, shortLived.Placed.Count);
        Assert.Equal(5, Shortfall(shortLived, 1).Reasons[PlacementReason.NoSpot]);

        // Ni après la fin de la campagne, ni après l'horizon.
        Assert.All(Run(Week(60, 8), Campaign(1, 7, days: 3)).Placed, p => Assert.True(p.Date <= Monday.AddDays(2)));
    }

    [Fact]
    public void A_campaign_without_an_approved_spot_is_explained()
    {
        var result = Run(Week(60, 8), Campaign(1, 7, spots: []));
        Assert.Empty(result.Placed);
        Assert.Equal(7, Shortfall(result, 1).Missing);
        Assert.Equal(7, Shortfall(result, 1).Reasons[PlacementReason.NoSpot]);
    }

    [Fact]
    public void Frozen_and_unusable_screens_receive_nothing()
    {
        var kept = new KeptPlacement(Id(1), Id(101), "other", 30_000);
        var result = Run(
        [
            Break(0, 8) with { IsFrozen = true, Kept = [kept] },
            Break(0, 9) with { IsFrozen = true },
            Break(0, 10) with { Issue = PlacementReason.Jingle },
            Break(0, 11),
        ], Campaign(1, 4, days: 1, already: 1));

        Assert.Equal(Id(5000 + (11 * 60)), Assert.Single(result.Placed).TemplateId);
        var shortfall = Shortfall(result, 1);
        Assert.Equal(2, shortfall.Missing);
        Assert.Equal(new Dictionary<string, int>
        {
            [PlacementReason.Frozen] = 1,
            [PlacementReason.Jingle] = 1,
            [PlacementReason.Used] = 2,
        }, shortfall.Reasons);
    }

    [Fact]
    public void A_kept_placement_takes_its_room_and_counts_for_the_rules()
    {
        var kept = new KeptPlacement(Id(9), Id(109), "health", 30_000);
        var screen = Break(0, 8) with { Kept = [kept] };
        var result = Run([screen], Campaign(1, 1, "health", days: 1), Campaign(2, 1, days: 1), Campaign(3, 1, days: 1));
        Assert.Equal(1, Assert.Single(result.Placed).Position);
        Assert.Equal(1, Shortfall(result, 1).Reasons[PlacementReason.Competitor]);
    }

    [Fact]
    public void Airings_already_placed_are_deducted() =>
        Assert.Equal(3, Run(Week(60, 8, 12), Campaign(1, 10, already: 7)).Placed.Count);

    [Fact]
    public void Airings_follow_the_period_and_vary_the_hours()
    {
        var result = Run(Week(60, 8, 10, 12, 14, 16), Campaign(1, 7));
        // Un par jour, et pas toujours à la même heure.
        Assert.Equal(7, result.Placed.Select(p => p.Date).Distinct().Count());
        Assert.True(result.Placed.Select(p => p.TemplateId).Distinct().Count() >= 3);

        // Deux par jour : jamais dans deux écrans voisins du même jour.
        var twice = Run(Week(60, 6, 9, 12, 15, 18, 21), Campaign(1, 14)).Placed;
        Assert.All(twice.GroupBy(p => p.Date), day => Assert.InRange(day.Count(), 1, 3));
    }

    [Fact]
    public void Window_weight_shares_the_airings()
    {
        PlacementWindow Range(int from, int to, int weight) =>
            new(new DayWindow(Every, new TimeOnly(from, 0), new TimeOnly(to, 0)), weight);
        var result = Run(Week(60, 7, 8, 9, 18, 19, 20), Campaign(1, 16, windows: [Range(7, 10, 3), Range(18, 21, 1)]));
        var morning = result.Placed.Count(p => p.TemplateId.CompareTo(Id(5000 + (12 * 60))) < 0);
        Assert.InRange(morning, 11, 13);
    }

    [Fact]
    public void A_long_campaign_only_gets_its_share_of_the_horizon()
    {
        var breaks = Enumerable.Range(0, 56).Select(day => Break(day, 8));
        var result = Run(breaks, Campaign(1, 28, days: 56));
        Assert.Equal(14, result.Placed.Count);
        Assert.All(result.Placed, p => Assert.True(p.Date <= Monday.AddDays(27)));
        Assert.Empty(result.Shortfalls);
    }

    [Fact]
    public void Versions_rotate_by_weight()
    {
        var even = Run(Week(60, 8), Campaign(1, 7, spots: [Spot(1), Spot(2)])).Placed
            .OrderBy(p => p.Date).Select(p => p.SpotId).ToList();
        Assert.All(even.Zip(even.Skip(1)), pair => Assert.NotEqual(pair.First, pair.Second));

        var weighted = Run(Week(60, 8, 12), Campaign(1, 12, spots: [Spot(1, weight: 3), Spot(2)])).Placed;
        Assert.Equal(9, weighted.Count(p => p.SpotId == Id(1001)));
    }

    [Fact]
    public void A_shorter_version_is_used_when_the_turn_does_not_fit()
    {
        var result = Run(Week(20, 8), Campaign(1, 7, spots: [Spot(1, 30), Spot(2, 15)]));
        Assert.Equal(7, result.Placed.Count);
        Assert.All(result.Placed, p => Assert.Equal(Id(1002), p.SpotId));
    }

    [Fact]
    public void Constrained_campaigns_go_first_then_priority_decides()
    {
        // La campagne 2 n'a qu'un écran possible : elle le garde face à une priorité plus haute.
        var only = new PlacementWindow(new DayWindow(Every, new TimeOnly(8, 0), new TimeOnly(9, 0)), 1);
        var narrow = Run([Break(0, 8, 30), Break(0, 10, 30), Break(0, 12, 30)],
            Campaign(1, 1, priority: 5, days: 1), Campaign(2, 1, priority: 1, days: 1, windows: [only]));
        Assert.Empty(narrow.Shortfalls);

        // À besoin égal, une seule place : la plus prioritaire passe.
        var equal = Run([Break(0, 8, 30)],
            Campaign(1, 1, priority: 1, days: 1), Campaign(2, 1, priority: 5, days: 1));
        Assert.Equal(Id(2), Assert.Single(equal.Placed).CampaignId);
    }

    [Fact]
    public void An_impossible_demand_does_not_take_everything()
    {
        var result = Run(Week(30, 8, 12), Campaign(1, 1000, priority: 1), Campaign(2, 14, priority: 5));
        Assert.Equal(14, result.Placed.Count);
        Assert.InRange(Count(result, 2), 7, 14);
        Assert.Equal(1000 - Count(result, 1), Shortfall(result, 1).Missing);
    }

    [Fact]
    public void A_missed_airing_is_replaced_in_its_own_window_first_and_soon()
    {
        PlacementWindow[] windows =
        [
            new(new DayWindow(Every, new TimeOnly(7, 0), new TimeOnly(9, 0)), 1),
            new(new DayWindow(Every, new TimeOnly(17, 0), new TimeOnly(19, 0)), 1),
        ];
        var evening = new MissedAiring(Id(900), Monday.AddDays(-1), new TimeOnly(18, 0));
        var one = Assert.Single(Run(Week(60, 8, 18),
            Campaign(1, 1, windows: windows) with { Missed = [evening] }).Placed);
        Assert.Equal((Monday, Id(5000 + (18 * 60)), evening.Id), (one.Date, one.TemplateId, one.MakesGoodId!.Value));

        // Plus aucun écran le soir : une autre tranche de la campagne vaut mieux que rien.
        var other = Assert.Single(Run(Week(60, 8), Campaign(1, 1, windows: windows) with { Missed = [evening] }).Placed);
        Assert.Equal((Monday, evening.Id), (other.Date, other.MakesGoodId!.Value));
    }

    [Fact]
    public void Replacements_come_on_top_of_the_normal_pace_one_a_day()
    {
        List<MissedAiring> missed =
            [.. Enumerable.Range(0, 3).Select(i => new MissedAiring(Id(900 + i), Monday.AddDays(-1), new(8 + i, 0)))];
        var plain = Run(Week(60, 8, 12, 16, 20), Campaign(1, 7)).Placed;
        var result = Run(Week(60, 8, 12, 16, 20), Campaign(1, 10) with { Missed = missed });

        Assert.Empty(result.Shortfalls);
        Assert.Equal(plain.Select(p => (p.Date, p.TemplateId)).Order(),
            result.Placed.Where(p => p.MakesGoodId is null).Select(p => (p.Date, p.TemplateId)).Order());
        var replacements = result.Placed.Where(p => p.MakesGoodId is not null).ToList();
        Assert.Equal(missed.Select(m => m.Id).Order(), replacements.Select(p => p.MakesGoodId!.Value).Order());
        Assert.Equal([Monday, Monday.AddDays(1), Monday.AddDays(2)], replacements.Select(p => p.Date).Order());
    }

    [Fact]
    public void Missed_airings_without_room_are_named_and_never_exceed_the_order()
    {
        List<MissedAiring> missed =
            [.. Enumerable.Range(0, 3).Select(i => new MissedAiring(Id(900 + i), Monday.AddDays(-1), new(8, 0)))];
        var shortfall = Shortfall(Run([Break(0, 8), Break(0, 9)], Campaign(1, 3, days: 1) with { Missed = missed }), 1);
        Assert.Equal(missed[2].Id, Assert.Single(shortfall.Unreplaced));

        // Commande réduite entre-temps : un seul passage reste dû.
        Assert.Single(Run(Week(60, 8), Campaign(1, 5, already: 4) with { Missed = missed }).Placed);
    }

    private static PlacementBreak ByHand(PlacementBreak screen, params int[] campaigns) =>
        screen with { Manual = [.. campaigns.Select((id, i) => new ManualSpot(Id(id), Id(1000 + id), Monday.ToDateTime(default).AddMinutes(i)))] };

    [Fact]
    public void A_manual_spot_keeps_its_screen_and_the_automate_works_around_it()
    {
        // 2 est à la main sur le seul écran : 1, pourtant prioritaire, ne le déloge pas.
        var result = Run([ByHand(Break(0, 8), 2)],
            Campaign(1, 1, "health", priority: 5, days: 1), Campaign(2, 1, "health", days: 1));
        Assert.Equal(Id(2), Assert.Single(result.Placed).CampaignId);
        Assert.Empty(result.Rejected);
        Assert.Equal(1, Shortfall(result, 1).Reasons[PlacementReason.Competitor]);
    }

    [Fact]
    public void A_manual_spot_counts_in_the_share_without_adding_to_it()
    {
        var breaks = Week(60, 8);
        breaks[0] = ByHand(breaks[0], 1);
        var result = Run(breaks, Campaign(1, 4));
        Assert.Equal(4, result.Placed.Count);
        Assert.Single(result.Placed, p => p.Date == Monday);
    }

    [Fact]
    public void A_manual_spot_is_never_exchanged_to_make_room()
    {
        var breaks = Week(30, 8);
        breaks[0] = ByHand(breaks[0], 1);
        // 2 n'a que lundi : un spot automatique lui céderait la place, pas un spot à la main.
        var result = Run(breaks, Campaign(1, 1), Campaign(2, 1, days: 1));
        Assert.Equal(Id(1), Assert.Single(result.Placed).CampaignId);
        Assert.Equal(1, Shortfall(result, 2).Missing);
    }

    [Fact]
    public void An_excluded_campaign_does_not_come_back_on_that_screen()
    {
        var breaks = Week(60, 8);
        breaks[2] = breaks[2] with { Excluded = [Id(1)] };
        var result = Run(breaks, Campaign(1, 7));
        Assert.Equal(6, result.Placed.Count);
        Assert.DoesNotContain(result.Placed, p => p.Date == Monday.AddDays(2));
        Assert.Equal(1, Shortfall(result, 1).Reasons[PlacementReason.Excluded]);
    }

    [Theory]
    [InlineData(PlacementReason.Quota)]
    [InlineData(PlacementReason.Window)]
    [InlineData(PlacementReason.Sector)]
    [InlineData(PlacementReason.TooLong)]
    [InlineData(PlacementReason.Full)]
    [InlineData(PlacementReason.Competitor)]
    [InlineData(PlacementReason.Advertiser)]
    [InlineData(PlacementReason.NoSpot)]
    [InlineData(PlacementReason.Campaign)]
    [InlineData(PlacementReason.Jingle)]
    public void A_manual_spot_still_obeys_the_hard_rules(string reason)
    {
        var first = Campaign(1, 1, "health", days: 1);
        var second = reason switch
        {
            PlacementReason.Quota => Campaign(2, 1, days: 1, already: 1),
            PlacementReason.Window => Campaign(2, 1, days: 1,
                windows: [new(new DayWindow(Every, new TimeOnly(12, 0), new TimeOnly(13, 0)), 1)]),
            PlacementReason.Sector => Campaign(2, 1, "alcohol", days: 1),
            PlacementReason.TooLong => Campaign(2, 1, days: 1, spots: [Spot(2, 90)]),
            PlacementReason.Full => Campaign(2, 1, days: 1, spots: [Spot(2, 45)]),
            PlacementReason.Competitor => Campaign(2, 1, "health", days: 1),
            PlacementReason.Advertiser => Campaign(2, 1, advertiser: 1, days: 1),
            PlacementReason.NoSpot => Campaign(2, 1, days: 1, spots: []),
            _ => Campaign(2, 1, days: 1),
        };
        var hour = reason == PlacementReason.Sector ? 18 : 8;
        var screen = reason switch
        {
            PlacementReason.Campaign => ByHand(Break(0, hour), 9),
            PlacementReason.Jingle => ByHand(Break(0, hour), 2) with { Issue = PlacementReason.Jingle },
            // Le premier saisi garde sa place : c'est le second qui est refusé.
            PlacementReason.Competitor or PlacementReason.Advertiser or PlacementReason.Full => ByHand(Break(0, hour), 1, 2),
            _ => ByHand(Break(0, hour), 2),
        };

        var rejected = Assert.Single(Run([screen], first, second).Rejected);

        Assert.Equal(reason, rejected.Reason);
    }

    [Fact]
    public void The_order_is_counted_across_screens_by_entry_date()
    {
        var early = Break(0, 8) with { Manual = [new(Id(1), Id(1001), new DateTimeOffset(2026, 5, 2, 0, 0, 0, TimeSpan.Zero))] };
        var late = Break(0, 12) with { Manual = [new(Id(1), Id(1001), new DateTimeOffset(2026, 5, 1, 0, 0, 0, TimeSpan.Zero))] };
        var result = Run([early, late], Campaign(1, 1, days: 1));
        Assert.Equal(late.TemplateId, Assert.Single(result.Placed).TemplateId);
        Assert.Equal(early.TemplateId, Assert.Single(result.Rejected).TemplateId);
    }

    [Fact]
    public void A_missed_airing_made_good_by_hand_is_not_replaced_twice()
    {
        var missed = new MissedAiring(Id(7), Monday.AddDays(-1), new TimeOnly(8, 0));
        var screen = Break(0, 8) with { Manual = [new(Id(1), Id(1001), MakesGoodId: missed.Id)] };
        var result = Run([screen, Break(0, 12)], Campaign(1, 1, days: 1) with { Missed = [missed] });
        Assert.Equal(missed.Id, Assert.Single(result.Placed).MakesGoodId);
        Assert.Empty(result.Shortfalls);
    }

    [Fact]
    public void An_exchange_makes_room_for_the_last_airing()
    {
        // 1 et 2 sont aussi contraintes l'une que l'autre. 1, prioritaire, prend parfois l'écran de 8h, le seul de 3.
        var early = new PlacementWindow(new DayWindow(Every, new TimeOnly(7, 0), new TimeOnly(11, 0)), 1);
        var late = new PlacementWindow(new DayWindow(Every, new TimeOnly(9, 0), new TimeOnly(13, 0)), 1);
        var breaks = new[] { Break(0, 8, 30), Break(0, 10, 30), Break(0, 12, 30) };
        for (var id = 1; id <= 40; id++)
        {
            // Trois places, trois passages : la seule façon de tout placer demande souvent un échange.
            var result = Run(breaks,
                Campaign(id, 1, priority: 5, days: 1, windows: [early]),
                Campaign(id + 100, 1, priority: 4, days: 1, windows: [late]),
                Campaign(id + 200, 1, priority: 1, days: 1, windows: [early]));
            Assert.Empty(result.Shortfalls);
            Assert.Equal(3, result.Placed.Select(p => p.TemplateId).Distinct().Count());
        }
    }

    [Fact]
    public void The_same_input_gives_the_same_result_whatever_its_order()
    {
        var campaigns = Enumerable.Range(1, 12).Select(n => Campaign(
            n, 5 + (n * 3), AdSector.All[n % AdSector.All.Count], priority: 1 + (n % 5),
            spots: [Spot(n), Spot(n + 100, 15, 2)])).ToArray();
        var breaks = Week(90, 6, 8, 10, 12, 16, 18, 20);
        var expected = Run(breaks, campaigns);

        var random = new Random(7);
        for (var i = 0; i < 5; i++)
        {
            var mixed = campaigns.Select(c => c with { Spots = [.. c.Spots.Reverse()] }).ToArray();
            random.Shuffle(mixed);
            var screens = breaks.ToArray();
            random.Shuffle(screens);
            var actual = Run(screens, mixed);
            Assert.Equal(expected.Placed, actual.Placed);
            Assert.Equal(expected.Shortfalls.Select(s => (s.CampaignId, s.Missing)),
                actual.Shortfalls.Select(s => (s.CampaignId, s.Missing)));
        }

        // Et toutes les contraintes tiennent ensemble.
        var byId = campaigns.ToDictionary(c => c.Id);
        foreach (var screen in expected.Placed.GroupBy(p => (p.TemplateId, p.Date)))
        {
            Assert.True(screen.Sum(p => p.DurationMs) <= 90_000);
            var sectors = screen.Select(p => byId[p.CampaignId].Sector).Where(s => s != AdSector.Other).ToList();
            Assert.Equal(sectors.Count, sectors.Distinct().Count());
        }
    }

    [Fact]
    public void Head_and_tail_are_shared()
    {
        var result = Run(Week(60, 8), Campaign(1, 7), Campaign(2, 7));
        Assert.InRange(result.Placed.Count(p => p.CampaignId == Id(1) && p.Position == 0), 3, 4);
    }

    [Fact]
    public void A_busy_station_is_placed_quickly()
    {
        // 30 écrans par jour pendant 28 jours, 60 campagnes qui demandent plus que la place.
        var breaks = Enumerable.Range(0, 28).SelectMany(day => Enumerable.Range(0, 30)
            .Select(n => Break(day, 6 + (n / 2), 120, n % 2 * 30)));
        var campaigns = Enumerable.Range(1, 60).Select(n => Campaign(
            n, 80, AdSector.All[n % AdSector.All.Count], days: 28, priority: 1 + (n % 5))).ToArray();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = Run(breaks, campaigns);
        Assert.NotEmpty(result.Placed);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"{watch.Elapsed}");
    }
}
