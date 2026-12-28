using System.Text;
using System.Text.Json;
using AzuraPortail.Infrastructure.AzuraCast;
using Microsoft.Extensions.Options;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests.AzuraCast;

public sealed class PluginClientTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static DateTimeOffset At(int hour, int minute, int second = 0) =>
        new(2026, 6, 10, hour, minute, second, TimeSpan.Zero);

    private static PlanItem Item(
        DateTimeOffset dueAt,
        PlanItemMode mode = PlanItemMode.Soft,
        params string[] media) =>
        new(Guid.NewGuid(), PlanItemKind.AdBreak, dueAt, dueAt.AddMinutes(15), mode, 80, media);

    private static BroadcastPlan Plan(long revision, params PlanItem[] items) =>
        new(1, revision, At(11, 0), At(23, 0), items);

    private static async Task<List<PluginPlay>> PlanPlaysAsync(SimulatorHost host) =>
        [.. (await host.Plugin.GetPlaysAsync(null, 500, Token)).Plays.Where(play => play.PlanItemId is not null)];

    [Fact]
    public async Task Queue_announces_three_tracks_and_marks_the_plan_ones()
    {
        await using var host = new SimulatorHost();
        host.Start(); // premier titre : 12:00:00, 215 s

        var music = await host.Plugin.GetQueueAsync(Token);

        Assert.Equal(3, music.Items.Count);
        Assert.Equal(At(12, 3, 35), music.Items[0].ExpectedAt);
        Assert.All(music.Items, item => Assert.Null(item.PlanItemId));

        // Une fois à l'antenne, un élément du plan quitte la file.
        var sound = host.AddSound("spot");
        var item = Item(At(12, 1), media: [sound]);
        await host.Plugin.PutPlanAsync(Plan(1, item), Token);
        host.Advance(220); // le spot passe : la file ne le contient plus

        Assert.DoesNotContain((await host.Plugin.GetQueueAsync(Token)).Items, i => i.PlanItemId == item.Id);
    }

    [Fact]
    public async Task Soft_item_starts_at_the_end_of_the_current_track_with_all_its_media()
    {
        await using var host = new SimulatorHost();
        host.Start(); // premier titre : 12:00:00, 215 s
        var first = host.AddSound("spot-1");
        var second = host.AddSound("spot-2");
        var item = Item(At(12, 1), media: [first, second]);
        await host.Plugin.PutPlanAsync(Plan(1, item), Token);

        host.Advance(300);
        var plays = await PlanPlaysAsync(host);

        Assert.Equal([first, second], plays.Select(play => play.MediaId));
        Assert.Equal([0, 1], plays.Select(play => play.MediaPosition!.Value));
        Assert.Equal(At(12, 3, 35), plays[0].StartedAt);
        Assert.Equal(At(12, 4, 5), plays[1].StartedAt);
        Assert.All(plays, play => Assert.Equal(item.Id, play.PlanItemId));
    }

    [Fact]
    public async Task Strict_item_interrupts_the_track_at_the_next_minute()
    {
        await using var host = new SimulatorHost();
        host.Start();
        var sound = host.AddSound("urgence");
        await host.Plugin.PutItemAsync(Item(At(12, 1, 20), PlanItemMode.Strict, sound), Token);

        host.Advance(200);
        var plays = (await host.Plugin.GetPlaysAsync(null, 500, Token)).Plays;

        Assert.Equal(At(12, 2), plays[0].EndedAt);
        Assert.Equal(At(12, 2), plays[1].StartedAt);
        Assert.Equal(sound, plays[1].MediaId);
    }

    [Fact]
    public async Task Interrupted_break_resumes_after_the_strict_item_and_loses_nothing()
    {
        await using var host = new SimulatorHost();
        host.Start();
        var first = host.AddSound("spot-1", 600);
        var second = host.AddSound("spot-2");
        var urgent = host.AddSound("urgence");
        await host.Plugin.PutPlanAsync(Plan(1, Item(At(12, 0), media: [first, second])), Token);
        host.Advance(400);
        await host.Plugin.PutItemAsync(Item(host.Time.Now, PlanItemMode.Strict, urgent), Token);

        host.Advance(1200);
        var plays = (await host.Plugin.GetPlaysAsync(null, 500, Token)).Plays;
        var start = plays.ToList().FindIndex(play => play.MediaId == first);

        Assert.Equal([first, urgent, first, second], plays.Skip(start).Take(4).Select(play => play.MediaId));
        // La reprise n'est pas une seconde preuve, et le son dure en tout le temps prévu.
        Assert.Null(plays[start + 2].PlanItemId);
        var aired = (plays[start].EndedAt - plays[start].StartedAt) + (plays[start + 2].EndedAt - plays[start + 2].StartedAt);
        Assert.Equal(TimeSpan.FromSeconds(600), aired);
    }

    [Fact]
    public async Task Item_is_never_played_after_its_window()
    {
        await using var host = new SimulatorHost();
        host.Start();
        var item = Item(At(12, 1), media: host.AddSound("spot")) with { WindowEnd = At(12, 2) };
        await host.Plugin.PutPlanAsync(Plan(1, item), Token);

        host.Advance(900);

        Assert.Empty(await PlanPlaysAsync(host));
    }

    [Fact]
    public async Task Nothing_is_consumed_during_a_live_show()
    {
        await using var host = new SimulatorHost();
        host.Start();
        host.Station.Write(station => station.SetLive(true, "Studio"));
        await host.Plugin.PutPlanAsync(Plan(1, Item(At(12, 1), media: host.AddSound("spot"))), Token);
        host.Advance(600);
        Assert.Empty(await PlanPlaysAsync(host));

        host.Station.Write(station => station.SetLive(false, ""));
        host.Advance(60);

        var play = Assert.Single(await PlanPlaysAsync(host));
        Assert.Equal(At(12, 10), play.StartedAt);
    }

    [Theory]
    [InlineData(300, 1)] // fenêtre encore ouverte : le reste de l'élément passe après le direct
    [InlineData(1200, 0)] // fenêtre passée : il est retiré
    public async Task Item_cut_by_a_live_show_ends_when_the_streamer_connects(int liveSeconds, int playedAfter)
    {
        await using var host = new SimulatorHost();
        host.Start(); // fin du premier titre : 12:03:35
        var item = Item(At(12, 1), media: [host.AddSound("spot-1"), host.AddSound("spot-2")]);
        await host.Plugin.PutPlanAsync(Plan(1, item), Token);
        host.Advance(225);
        host.Station.Write(station => station.SetLive(true, "Studio"));

        host.Advance(liveSeconds);
        host.Station.Write(station => station.SetLive(false, ""));
        host.Advance(60);

        var plays = await PlanPlaysAsync(host);
        Assert.Equal(At(12, 3, 45), plays[0].EndedAt);
        Assert.Equal(playedAfter, plays.Count - 1);
    }

    [Fact]
    public async Task Same_title_twice_in_a_row_is_proved_only_once()
    {
        await using var host = new SimulatorHost();
        host.Start();
        var first = host.AddSound("a/spot");
        await host.Plugin.PutPlanAsync(Plan(1, Item(At(12, 1), media: [first, host.AddSound("b/spot")])), Token);

        host.Advance(300);

        Assert.Equal(first, Assert.Single(await PlanPlaysAsync(host)).MediaId);
    }

    [Fact]
    public async Task Live_track_without_media_or_listeners_is_readable()
    {
        using var http = new HttpClient(new FixedAnswer(
            """{"cursor":"2","plays":[{"historyId":2,"planItemId":null,"mediaPosition":null,"mediaId":null,"startedAt":"2026-06-10T12:00:00Z","endedAt":"2026-06-10T12:03:00Z","listeners":null,"live":true}]}"""))
        {
            BaseAddress = new Uri("http://azuracast.test"),
        };
        var client = new AzuraCastPluginClient(http, Options.Create(new AzuraCastOptions
        {
            BaseUrl = "http://azuracast.test",
            AllowHttp = true,
            StationId = 1,
            ApiKey = "cle",
        }));

        var play = Assert.Single((await client.GetPlaysAsync(null, 500, Token)).Plays);

        Assert.Null(play.MediaId);
        Assert.Null(play.Listeners);
    }

    [Fact]
    public async Task Track_in_progress_is_not_delivered_and_the_cursor_moves_forward()
    {
        await using var host = new SimulatorHost();
        host.Start();

        var empty = await host.Plugin.GetPlaysAsync(null, 500, Token);
        Assert.Empty(empty.Plays);
        Assert.Equal("0", empty.Cursor);

        host.Advance(500);
        var first = await host.Plugin.GetPlaysAsync(empty.Cursor, 1, Token);
        var second = await host.Plugin.GetPlaysAsync(first.Cursor, 500, Token);
        var third = await host.Plugin.GetPlaysAsync(second.Cursor, 500, Token);

        Assert.Equal(1, Assert.Single(first.Plays).HistoryId);
        Assert.Equal(2, Assert.Single(second.Plays).HistoryId);
        Assert.Empty(third.Plays);
        Assert.Equal(second.Cursor, third.Cursor);
    }

    [Fact]
    public async Task Revisions_are_controlled()
    {
        await using var host = new SimulatorHost();
        var plan = Plan(5, Item(At(13, 0), media: host.AddSound("spot")));
        await host.Plugin.PutPlanAsync(plan, Token);
        await host.Plugin.PutPlanAsync(plan, Token);

        foreach (var revision in new long[] { 5, 4 })
        {
            var error = await Assert.ThrowsAsync<AzuraCastException>(
                () => host.Plugin.PutPlanAsync(Plan(revision), Token));
            Assert.Equal(AzuraCastErrors.StaleRevision, error.Code);
        }

        Assert.Equal(5, (await host.Plugin.GetHealthAsync(Token)).PlanRevision);
    }

    [Fact]
    public async Task Unknown_media_refuses_the_whole_plan_and_keeps_the_old_one()
    {
        await using var host = new SimulatorHost();
        host.Start();
        var kept = Item(At(12, 1), media: host.AddSound("spot"));
        await host.Plugin.PutPlanAsync(Plan(1, kept), Token);

        var error = await Assert.ThrowsAsync<AzuraCastException>(() => host.Plugin.PutPlanAsync(
            Plan(2, Item(At(12, 1), media: "inconnu")), Token));

        Assert.Equal(AzuraCastErrors.UnknownMedia, error.Code);
        Assert.Equal(["inconnu"], error.Media);
        host.Advance(300);
        Assert.Equal(kept.Id, Assert.Single(await PlanPlaysAsync(host)).PlanItemId);
    }

    [Fact]
    public async Task Started_item_cannot_be_changed_or_cancelled()
    {
        await using var host = new SimulatorHost();
        host.Start();
        var item = Item(At(12, 1), media: host.AddSound("spot", 120));
        await host.Plugin.PutItemAsync(item, Token);
        host.Advance(230);

        var changed = await Assert.ThrowsAsync<AzuraCastException>(
            () => host.Plugin.PutItemAsync(item with { Priority = 10 }, Token));
        var cancelled = await Assert.ThrowsAsync<AzuraCastException>(
            () => host.Plugin.DeleteItemAsync(item.Id, Token));

        Assert.Equal(AzuraCastErrors.ItemStarted, changed.Code);
        Assert.Equal(AzuraCastErrors.ItemStarted, cancelled.Code);
    }

    [Fact]
    public async Task Cancelled_item_is_not_played()
    {
        await using var host = new SimulatorHost();
        host.Start();
        var item = Item(At(12, 1), media: host.AddSound("spot"));
        await host.Plugin.PutItemAsync(item, Token);
        await host.Plugin.DeleteItemAsync(item.Id, Token);

        host.Advance(600);

        Assert.Empty(await PlanPlaysAsync(host));
        var error = await Assert.ThrowsAsync<AzuraCastException>(
            () => host.Plugin.DeleteItemAsync(item.Id, Token));
        Assert.Equal(AzuraCastErrors.NotFound, error.Code);
    }

    [Fact]
    public void Plan_is_written_with_the_contract_names()
    {
        var item = new PlanItem(
            Guid.Parse("0194f3c2-7b1e-7c4a-9d57-1f0f6f1b2a10"),
            PlanItemKind.AdBreak, At(6, 20), At(6, 35), PlanItemMode.Soft, 80, ["a1"]);

        var json = JsonSerializer.Serialize(item, JsonSerializerOptions.Web);

        Assert.Equal(
            """{"id":"0194f3c2-7b1e-7c4a-9d57-1f0f6f1b2a10","kind":"ad_break","dueAt":"2026-06-10T06:20:00+00:00","windowEnd":"2026-06-10T06:35:00+00:00","mode":"soft","priority":80,"media":["a1"]}""",
            json.Replace("\\u002B", "+", StringComparison.Ordinal));
    }

    [Fact]
    public void A_prepared_show_is_written_with_its_voices()
    {
        var item = new PlanItem(
            Guid.Parse("0194f3c2-7b1e-7c4a-9d57-1f0f6f1b2a10"),
            PlanItemKind.Show, At(6, 0), At(7, 0), PlanItemMode.Soft, 30, ["a1", "v1", "a2", "v2", "a3"],
            Voices: [new(1, new(3000, 2000, -12)), new(3, null)]);

        var json = JsonSerializer.Serialize(item, JsonSerializerOptions.Web);

        // Ce texte exact est accepté par le plugin 0.11.0 sur une vraie station.
        Assert.Equal(
            """{"id":"0194f3c2-7b1e-7c4a-9d57-1f0f6f1b2a10","kind":"show","dueAt":"2026-06-10T06:00:00+00:00","windowEnd":"2026-06-10T07:00:00+00:00","mode":"soft","priority":30,"media":["a1","v1","a2","v2","a3"],"voices":[{"position":1,"mix":{"voiceLeadMs":3000,"nextLeadMs":2000,"musicDuckDb":-12}},{"position":3,"mix":null}]}""",
            json.Replace("\u002B", "+", StringComparison.Ordinal));
    }

    private sealed class FixedAnswer(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage { Content = new StringContent(json, Encoding.UTF8, "application/json") });
    }
}
