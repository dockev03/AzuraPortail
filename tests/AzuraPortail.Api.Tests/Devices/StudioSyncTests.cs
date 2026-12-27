using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Plays;
using AzuraPortail.Core.Segments;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Playout;
using AzuraPortail.Infrastructure.Plays;
using AzuraPortail.StudioSimulator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Api.Tests.Devices;

/// <summary>Le simulateur d'AntennaLive contre l'API réelle (STU-02, STU-03). Départ à 12:00 UTC.</summary>
public sealed class StudioSyncTests
{
    private const string Prefix = "/api/studio/v1/";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static DateTimeOffset At(int hour, int minute) => new(2026, 6, 10, hour, minute, 0, TimeSpan.Zero);

    [Fact]
    public async Task Plan_carries_breaks_and_segments_and_answers_304_when_unchanged()
    {
        await using var test = await Test.StartAsync();
        var jingle = await test.AddSoundAsync("Ouverture", AudioKind.Jingle);
        var spot = await test.AddSoundAsync("Boulangerie", AudioKind.Spot);
        var item = await test.PublishAsync(At(13, 0), jingle, spot, jingle);
        var segment = await test.PublishAsync(At(14, 0), PlayoutSource.Segment, spot);
        await test.AddSegmentAsync(segment, spot, "Et maintenant, le pain.");
        await test.PublishAsync(At(12, 0).AddHours(49), spot);

        Assert.True(await test.Studio.SyncPlanAsync(Token));
        var plan = test.Studio.Plan!;

        Assert.Equal((1, 3L), (plan.Version, plan.Revision));
        Assert.Equal([item, segment], plan.Items.Select(i => i.Id));
        var first = plan.Items[0];
        Assert.Equal(("ad_break", "Écran", "soft", true, null),
            (first.Kind, first.Label, first.Mode, first.Locked, first.Intro));
        Assert.Equal((At(13, 0), At(13, 15)), (first.DueAt, first.WindowEnd));
        Assert.Equal([(0, "jingle"), (1, "spot"), (2, "jingle")], first.Media.Select(m => (m.Position, m.Role)));
        Assert.Equal(("segment", false, "Et maintenant, le pain."),
            (plan.Items[1].Kind, plan.Items[1].Locked, plan.Items[1].Intro));

        Assert.False(await test.Studio.SyncPlanAsync(Token));
        await test.WithPlanAsync(p => p.CancelAsync(test.StationId, item, Token));
        Assert.True(await test.Studio.SyncPlanAsync(Token));
        Assert.Equal([segment], test.Studio.Plan!.Items.Select(i => i.Id));
        Assert.True(test.Studio.Plan.Revision > plan.Revision);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(49)]
    public async Task Hours_out_of_range_are_refused(int hours)
    {
        await using var test = await Test.StartAsync();
        var response = await test.Studio.SendAsync(HttpMethod.Get, $"plan?hours={hours}", Token);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Item_already_played_by_the_h24_or_out_of_its_window_leaves_the_plan()
    {
        await using var test = await Test.StartAsync();
        var spot = await test.AddSoundAsync("Spot");
        var played = await test.PublishAsync(At(12, 0), spot);
        await test.PublishAsync(At(12, 5), spot);
        await test.WithDbAsync(async db =>
        {
            db.Plays.Add(new Play
            {
                StationId = test.StationId,
                EventId = "h24:1",
                Origin = PlayOrigin.H24,
                StartedAt = At(12, 0),
                EndedAt = At(12, 0).AddSeconds(30),
                PlanItemId = played,
                MediaPosition = 0,
            });
            await db.SaveChangesAsync(Token);
        });

        await test.Studio.SyncPlanAsync(Token);
        Assert.NotEqual(played, Assert.Single(test.Studio.Plan!.Items).Id);

        test.Host.Time.Now = At(12, 20); // Fenêtre de 15 min : dernier départ à 12:20 exclu.
        await test.Studio.SyncPlanAsync(Token);
        Assert.Empty(test.Studio.Plan!.Items);
    }

    [Fact]
    public async Task Sounds_of_the_plan_are_copied_checked_and_resumable()
    {
        await using var test = await Test.StartAsync();
        var spot = await test.AddSoundAsync("Spot");
        var other = await test.AddSoundAsync("Hors plan");
        await test.PublishAsync(At(13, 0), spot);
        await test.Studio.SyncPlanAsync(Token);
        var sound = test.Studio.Plan!.Items[0].Media[0];

        Assert.True(await test.Studio.CopyAsync(sound, Token));

        using var part = await test.Studio.SendAsync(
            HttpMethod.Get, $"media/{spot.Id}", Token, r => r.Headers.Range = new RangeHeaderValue(100, null));
        Assert.Equal(HttpStatusCode.PartialContent, part.StatusCode);
        Assert.Equal("audio/mpeg", part.Content.Headers.ContentType!.MediaType);
        Assert.Equal(test.Bytes(spot)[100..], await part.Content.ReadAsByteArrayAsync(Token));

        foreach (var id in new[] { other.Id, Guid.NewGuid() })
        {
            using var refused = await test.Studio.SendAsync(HttpMethod.Get, $"media/{id}", Token);
            Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        }
    }

    [Fact]
    public async Task Sound_with_a_wrong_hash_is_never_playable()
    {
        await using var test = await Test.StartAsync();
        var spot = await test.AddSoundAsync("Spot");
        await test.PublishAsync(At(13, 0), spot);
        await test.Studio.SyncPlanAsync(Token);
        await File.WriteAllBytesAsync(test.PathOf(spot), [1, 2, 3], Token);

        var sound = test.Studio.Plan!.Items[0].Media[0];
        Assert.False(await test.Studio.CopyAsync(sound, Token));
        Assert.False(test.Studio.IsPlayable(sound));
    }

    [Fact]
    public async Task Same_play_sent_ten_times_at_once_counts_once_and_a_different_one_is_refused()
    {
        await using var test = await Test.StartAsync();
        var id = Guid.NewGuid();
        var play = new PlayBody(At(11, 50), At(11, 53), "deck_a", Title: "Été Indien", Artist: "Joe Dassin", Isrc: "FRZ037500010");

        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => test.Studio.PutPlayAsync(id, play, Token)));

        // Même instant, écrit à l'heure de Paris : c'est le même passage.
        await test.Studio.PutPlayAsync(id, play with { StartedAt = play.StartedAt.ToOffset(TimeSpan.FromHours(2)) }, Token);
        var refused = await Assert.ThrowsAsync<StudioApiException>(() =>
            test.Studio.PutPlayAsync(id, play with { EndedAt = At(11, 54) }, Token));
        Assert.Equal((HttpStatusCode.Conflict, "event_conflict"), (refused.Status, refused.Code));
        var stored = Assert.Single(await test.PlaysAsync());
        Assert.Equal((PlayOrigin.Studio, "Été Indien", "Joe Dassin", "FRZ037500010", At(11, 53)),
            (stored.Origin, stored.Title, stored.Artist, stored.Isrc, stored.EndedAt));
    }

    [Fact]
    public async Task Incomplete_plays_are_refused_but_a_long_or_unsigned_title_is_kept()
    {
        await using var test = await Test.StartAsync();
        var music = new PlayBody(At(11, 0), At(11, 3), "deck_a", Title: "Titre", Artist: "");
        PlayBody[] wrong =
        [
            music with { Title = null },
            music with { Title = " " },
            music with { Artist = null },
            music with { EndedAt = At(10, 59) },
            music with { Source = "" },
            music with { Isrc = new string('A', 16) },
            music with { MediaId = Guid.NewGuid() },
            music with { PlanItemId = Guid.NewGuid() },
            music with { PlanItemId = Guid.NewGuid(), MediaId = Guid.NewGuid() },
            music with { PlanItemId = Guid.NewGuid(), MediaId = Guid.NewGuid(), MediaPosition = -1 },
        ];
        foreach (var play in wrong)
        {
            var refused = await Assert.ThrowsAsync<StudioApiException>(() =>
                test.Studio.PutPlayAsync(Guid.NewGuid(), play, Token));
            Assert.Equal((HttpStatusCode.BadRequest, "invalid_request"), (refused.Status, refused.Code));
        }

        // Un émoji à cheval sur la limite et un caractère nul ne bloquent pas l'enregistrement.
        await test.Studio.PutPlayAsync(
            Guid.NewGuid(), music with { Title = "\0" + new string('é', 299) + "🎵" }, Token);

        var stored = Assert.Single(await test.PlaysAsync());
        Assert.Equal((new string('é', 299), null), (stored.Title, stored.Artist));
    }

    [Fact]
    public async Task Play_in_the_future_is_refused_then_accepted_and_warns_admins_once_a_day()
    {
        await using var test = await Test.StartAsync();
        var id = Guid.NewGuid();
        var play = new PlayBody(At(12, 6), At(12, 9), "deck_a", Title: "Titre", Artist: "Artiste");
        for (var i = 0; i < 3; i++)
        {
            var refused = await Assert.ThrowsAsync<StudioApiException>(() => test.Studio.PutPlayAsync(id, play, Token));
            Assert.Equal((HttpStatusCode.UnprocessableEntity, "clock_skew"), (refused.Status, refused.Code));
        }

        await test.WithDbAsync(async db => Assert.Equal(1, await db.Notifications.CountAsync(
            n => n.Type == "supervision.studio_clock_skew", Token)));
        test.Host.Time.Now = At(12, 1); // Exactement 5 min d'avance : toléré.
        await test.Studio.PutPlayAsync(id, play, Token);
        Assert.Single(await test.PlaysAsync());
    }

    [Fact]
    public async Task Break_played_in_the_studio_is_proven_even_with_the_same_jingle_twice()
    {
        await using var test = await Test.StartAsync();
        var jingle = await test.AddSoundAsync("Jingle", AudioKind.Jingle);
        var spot = await test.AddSoundAsync("Spot");
        var id = await test.PublishAsync(At(12, 0), jingle, spot, jingle);
        await test.Studio.SyncPlanAsync(Token);
        await test.Studio.PutStateAsync(live: true, Token);
        var item = test.Studio.Plan!.Items[0];

        test.Host.Time.Now = At(12, 5);
        test.Studio.Finish(item, item.Media[0], At(12, 1));
        test.Studio.Finish(item, item.Media[1], At(12, 2));
        await test.Studio.SendPlaysAsync(Token);
        Assert.Equal(2, await test.CountJobsAsync(PlanSettler.Type));
        await test.SettleAsync();
        var half = await test.ItemAsync(id);
        Assert.Equal((PlayoutStatus.Planned, At(12, 1)), (half.Status, half.StudioStartedAt));

        test.Studio.Finish(item, item.Media[2], At(12, 3));
        await test.Studio.SendPlaysAsync(Token);
        await test.SettleAsync();
        var done = await test.ItemAsync(id);
        Assert.Equal(PlayoutStatus.Aired, done.Status);
        Assert.All(done.Media, m => Assert.Equal(PlayoutStatus.Aired, m.Status));
        Assert.All(await test.PlaysAsync(), p => Assert.NotNull(p.MediaRef));
    }

    [Fact]
    public async Task Play_of_a_replaced_sound_is_kept_without_proving_the_new_one()
    {
        await using var test = await Test.StartAsync();
        var old = await test.AddSoundAsync("Ancien");
        var id = await test.PublishAsync(At(13, 0), old);
        await test.Studio.SyncPlanAsync(Token);
        var item = test.Studio.Plan!.Items[0];
        var fresh = await test.AddSoundAsync("Nouveau");
        await test.WithPlanAsync(p => p.ReplaceAsync(test.StationId, id, Test.Request(At(13, 0), fresh), Token));

        test.Host.Time.Now = At(13, 5);
        test.Studio.Finish(item, item.Media[0], At(13, 1));
        await test.Studio.SendPlaysAsync(Token);
        await test.SettleAsync();

        var stored = Assert.Single(await test.PlaysAsync());
        Assert.Equal((id, null, old.Id), (stored.PlanItemId, stored.MediaPosition, stored.AudioVersionId));
        Assert.Equal(PlayoutStatus.Planned, (await test.ItemAsync(id)).Status);
    }

    [Fact]
    public async Task Two_hour_outage_during_a_live_gives_no_false_miss_and_plays_come_back_once()
    {
        await using var test = await Test.StartAsync();
        var spot = await test.AddSoundAsync("Spot");
        var played = await test.PublishAsync(At(12, 10), spot);
        var skipped = await test.PublishAsync(At(12, 30), spot);
        await test.Studio.SyncPlanAsync(Token);
        await test.Studio.CopyAsync(test.Studio.Plan!.Items[0].Media[0], Token);
        await test.Studio.PutStateAsync(live: true, Token);

        // Coupure de 12:00 à 14:00. L'écran copié passe, rien n'en est dit au portail.
        var item = test.Studio.Plan.Items.Single(i => i.Id == played);
        Assert.True(test.Studio.IsPlayable(item.Media[0]));
        test.Studio.Finish(item, item.Media[0], At(12, 11));
        test.Host.Time.Now = At(14, 0);
        await test.SettleAsync();
        Assert.Equal(PlayoutStatus.Planned, (await test.ItemAsync(played)).Status);
        Assert.Equal(PlayoutStatus.Planned, (await test.ItemAsync(skipped)).Status);

        // Au retour, tant qu'il reste des passages à envoyer, rien n'est jugé manqué.
        await test.Studio.PutStateAsync(live: true, Token);
        await test.SettleAsync();
        Assert.Equal(PlayoutStatus.Planned, (await test.ItemAsync(skipped)).Status);

        await test.Studio.SendPlaysAsync(Token);
        await test.Studio.PutStateAsync(live: true, Token);
        await test.SettleAsync();
        Assert.Equal(PlayoutStatus.Aired, (await test.ItemAsync(played)).Status);
        Assert.Equal(PlayoutStatus.Missed, (await test.ItemAsync(skipped)).Status);
        Assert.Single(await test.PlaysAsync());
    }

    [Fact]
    public async Task Studio_starts_a_break_only_once_it_holds_it()
    {
        await using var test = await Test.StartAsync();
        var spot = await test.AddSoundAsync("Spot");
        await test.PublishAsync(At(12, 0), spot);
        await test.PublishAsync(At(12, 30), PlayoutSource.Segment, spot);
        await test.Studio.SyncPlanAsync(Token);
        await test.Studio.CopyAsync(test.Studio.Plan!.Items[0].Media[0], Token);
        Assert.Equal(["h24", null], test.Studio.Plan.Items.Select(i => i.Air));
        Assert.False(test.Studio.MayStart(test.Studio.Plan.Items[0], At(12, 1)));

        await test.Studio.PutStateAsync(live: true, Token);
        await test.HandleAsync(StudioHandover.Type);

        Assert.True(await test.Studio.SyncPlanAsync(Token));
        Assert.Equal(["studio", null], test.Studio.Plan.Items.Select(i => i.Air));
        Assert.True(test.Studio.MayStart(test.Studio.Plan.Items[0], At(12, 1)));
        Assert.False(test.Studio.MayStart(test.Studio.Plan.Items[0], At(12, 16)));
    }

    [Fact]
    public async Task Silent_studio_is_waited_for_a_day_then_a_late_proof_still_corrects()
    {
        await using var test = await Test.StartAsync();
        var spot = await test.AddSoundAsync("Spot");
        var id = await test.PublishAsync(At(12, 10), spot);
        await test.Studio.SyncPlanAsync(Token);
        await test.Studio.PutStateAsync(live: true, Token);
        var item = test.Studio.Plan!.Items[0];
        test.Studio.Finish(item, item.Media[0], At(12, 11));

        // Fenêtre 12:25, son de 30 s, 15 min de marge : jugeable à 12:40:30, le lendemain sans le studio.
        test.Host.Time.Now = At(12, 40).AddDays(1).AddSeconds(29);
        await test.SettleAsync();
        Assert.Equal(PlayoutStatus.Planned, (await test.ItemAsync(id)).Status);
        test.Host.Time.Now = At(12, 40).AddDays(1).AddSeconds(30);
        await test.SettleAsync();
        Assert.Equal(PlayoutStatus.Missed, (await test.ItemAsync(id)).Status);

        test.Host.Time.Now += TimeSpan.FromHours(1);
        await test.Studio.SendPlaysAsync(Token);
        await test.SettleAsync();
        Assert.Equal(PlayoutStatus.Aired, (await test.ItemAsync(id)).Status);
    }

    [Fact]
    public async Task Studio_switched_off_after_its_live_does_not_delay_the_verdict()
    {
        await using var test = await Test.StartAsync();
        var spot = await test.AddSoundAsync("Spot");
        var id = await test.PublishAsync(At(12, 10), spot);
        await test.Studio.PutStateAsync(live: true, Token);
        test.Host.Time.Now = At(12, 12);
        await test.Studio.PutStateAsync(live: false, Token); // Tout est envoyé, puis le PC s'éteint.

        test.Host.Time.Now = At(12, 41);
        await test.SettleAsync();

        Assert.Equal(PlayoutStatus.Missed, (await test.ItemAsync(id)).Status);
    }

    [Fact]
    public async Task State_opens_and_closes_the_live_session()
    {
        await using var test = await Test.StartAsync();
        await test.Studio.PutStateAsync(live: true, Token);
        await test.WithDbAsync(async db =>
            Assert.Equal(LiveSource.Studio, (await db.LiveSessions.SingleAsync(s => s.EndedAt == null, Token)).Source));

        test.Host.Time.Now = At(13, 0);
        await test.Studio.PutStateAsync(live: false, Token);
        await test.WithDbAsync(async db =>
            Assert.Equal(At(13, 0), (await db.LiveSessions.SingleAsync(Token)).EndedAt));

        using var wrong = await test.Studio.SendAsync(HttpMethod.Put, "state", Token, r => r.Content = JsonContent.Create(
            new { live = true, micOpen = false, planRevision = 1, missingMedia = 0, pendingPlays = -1 }));
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
    }

    [Fact]
    public async Task Last_minute_change_is_applied_only_once_the_h24_and_the_studio_confirm_it()
    {
        await using var test = await Test.StartAsync();
        var old = await test.AddSoundAsync("Ancien");
        var fresh = await test.AddSoundAsync("Nouveau");
        var soon = await test.PublishAsync(At(12, 30), old);
        var later = await test.PublishAsync(At(15, 0), old);
        await test.PushPlanAsync();
        await test.Studio.SyncPlanAsync(Token);

        await test.WithPlanAsync(p => p.ReplaceAsync(test.StationId, soon, Test.Request(At(12, 30), fresh), Token));
        await test.WithPlanAsync(p => p.ReplaceAsync(test.StationId, later, Test.Request(At(15, 0), fresh), Token));
        var message = Assert.Single(
            (await test.Studio.InboxAsync(Token)).Messages, m => m.Change == "replaced");
        Assert.Equal((soon, "plan_change", null), (message.PlanItemId, message.Type, message.SeenAt));
        Assert.DoesNotContain((await test.Studio.InboxAsync(Token)).Messages, m => m.PlanItemId == later);

        await test.Studio.SeenAsync(message.Id, Token);
        test.Host.Time.Now = At(12, 1);
        await test.Studio.SeenAsync(message.Id, Token);
        Assert.Equal(At(12, 0), (await test.AlertAsync(message.Id)).SeenAt);

        // Ancienne révision, puis nouvelle avec un son manquant : rien n'est appliqué au studio.
        await test.Studio.PutStateAsync(live: false, Token);
        await test.Studio.SyncPlanAsync(Token);
        await test.Studio.PutStateAsync(live: false, Token);
        var waiting = await test.AlertAsync(message.Id);
        Assert.Equal((null, null), (waiting.AppliedH24At, waiting.AppliedStudioAt));

        foreach (var sound in test.Studio.Plan!.Items.SelectMany(i => i.Media))
        {
            await test.Studio.CopyAsync(sound, Token);
        }

        await test.Studio.PutStateAsync(live: false, Token);
        await test.PushPlanAsync();
        var applied = await test.AlertAsync(message.Id);
        Assert.Equal((At(12, 1), At(12, 1)), (applied.AppliedH24At, applied.AppliedStudioAt));
    }

    [Fact]
    public async Task Old_sound_heard_after_the_change_is_reported_too_late()
    {
        await using var test = await Test.StartAsync();
        var old = await test.AddSoundAsync("Ancien");
        var fresh = await test.AddSoundAsync("Nouveau");
        var id = await test.PublishAsync(At(12, 30), old);
        await test.Studio.SyncPlanAsync(Token);
        var item = test.Studio.Plan!.Items[0];
        await test.WithPlanAsync(p => p.ReplaceAsync(test.StationId, id, Test.Request(At(12, 30), fresh), Token));
        Assert.False((await test.OnAirAsync()).GetProperty("alerts")[0].GetProperty("tooLate").GetBoolean());

        test.Host.Time.Now = At(12, 35);
        test.Studio.Finish(item, item.Media[0], At(12, 30));
        await test.Studio.SendPlaysAsync(Token);

        Assert.True((await test.OnAirAsync()).GetProperty("alerts")[0].GetProperty("tooLate").GetBoolean());
    }

    [Fact]
    public async Task Item_kept_by_the_studio_is_too_late_and_never_applied()
    {
        await using var test = await Test.StartAsync();
        var sound = await test.AddSoundAsync("Spot");
        var added = await test.AddSoundAsync("Ajout");
        var id = await test.PublishAsync(At(12, 30), sound);

        // Ajout d'un son, aucun retiré : aucun passage ne pourra révéler le retard.
        await test.WithPlanAsync(
            p => p.ReplaceAsync(test.StationId, id, Test.Request(At(12, 30), sound, added), Token));
        await test.Studio.SyncPlanAsync(Token);
        foreach (var media in test.Studio.Plan!.Items.SelectMany(i => i.Media))
        {
            await test.Studio.CopyAsync(media, Token);
        }

        test.Studio.KeptItems.Add(id);
        await test.Studio.PutStateAsync(live: true, Token);

        var latest = (await test.Studio.InboxAsync(Token)).Messages.Single();
        var alert = await test.AlertAsync(latest.Id);
        Assert.Equal((At(12, 0), null), (alert.KeptByStudioAt, alert.AppliedStudioAt));
        Assert.True((await test.OnAirAsync()).GetProperty("alerts")[0].GetProperty("tooLate").GetBoolean());

        // L'ajout initial, antérieur, n'est pas concerné.
        await test.WithDbAsync(async db => Assert.Equal(1, await db.StudioAlerts.CountAsync(
            a => a.KeptByStudioAt == null && a.AppliedStudioAt == At(12, 0), Token)));
    }

    [Fact]
    public async Task Too_many_kept_items_are_refused()
    {
        await using var test = await Test.StartAsync();
        foreach (var id in Enumerable.Range(0, 101).Select(_ => Guid.NewGuid()))
        {
            test.Studio.KeptItems.Add(id);
        }

        var refused = await Assert.ThrowsAsync<StudioApiException>(() => test.Studio.PutStateAsync(live: false, Token));
        Assert.Equal(HttpStatusCode.BadRequest, refused.Status);
    }

    [Fact]
    public async Task Withdrawn_segment_keeps_its_alert()
    {
        await using var test = await Test.StartAsync();
        var sound = await test.AddSoundAsync("Chronique", AudioKind.Segment);
        var item = await test.PublishAsync(At(12, 30), PlayoutSource.Segment, sound);
        var segment = await test.AddSegmentAsync(item, sound, "Lancement");

        using var withdrawn = await test.Admin.SendAsync(HttpMethod.Post, $"/api/segments/{segment}/withdraw", null);
        Assert.Equal(HttpStatusCode.NoContent, withdrawn.StatusCode);

        var message = (await test.Studio.InboxAsync(Token)).Messages.Single(m => m.Change == "withdrawn");
        using var listed = await test.Admin.SendAsync(HttpMethod.Get, "/api/segments", null);
        var alert = (await listed.Content.ReadFromJsonAsync<JsonElement>(Token))[0].GetProperty("alert");
        Assert.Equal((message.Id, "withdrawn"), (alert.GetProperty("id").GetGuid(), alert.GetProperty("change").GetString()));
    }

    [Fact]
    public async Task Marker_sent_again_counts_once_and_shows_on_air()
    {
        await using var test = await Test.StartAsync();
        var id = Guid.NewGuid();
        var at = At(11, 59).AddTicks(1234567);

        await test.Studio.PutMarkerAsync(id, at, " Fou rire ", Token);
        await test.Studio.PutMarkerAsync(id, at, "Fou rire", Token);
        var refused = await Assert.ThrowsAsync<StudioApiException>(() =>
            test.Studio.PutMarkerAsync(id, at, "Autre", Token));
        Assert.Equal((HttpStatusCode.Conflict, "event_conflict"), (refused.Status, refused.Code));
        var skew = await Assert.ThrowsAsync<StudioApiException>(() =>
            test.Studio.PutMarkerAsync(Guid.NewGuid(), At(12, 6), null, Token));
        Assert.Equal("clock_skew", skew.Code);
        using var unknown = await test.Studio.SendAsync(
            HttpMethod.Put, $"events/{Guid.NewGuid()}", Token,
            r => r.Content = JsonContent.Create(new { type = "incident", at }));
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);

        var marker = Assert.Single((await test.OnAirAsync()).GetProperty("markers").EnumerateArray());
        Assert.Equal(("Fou rire", "Studio 1"),
            (marker.GetProperty("label").GetString(), marker.GetProperty("device").GetString()));
    }

    [Fact]
    public async Task Unknown_alert_is_not_found()
    {
        await using var test = await Test.StartAsync();
        var refused = await Assert.ThrowsAsync<StudioApiException>(() => test.Studio.SeenAsync(Guid.NewGuid(), Token));
        Assert.Equal(HttpStatusCode.NotFound, refused.Status);
    }

    [Fact]
    public async Task Encoder_and_signed_in_admin_are_kept_out()
    {
        await using var test = await Test.StartAsync("encoder");
        var play = new { startedAt = At(11, 0), endedAt = At(11, 3), source = "deck_a", title = "T", artist = "A" };
        var state = new { live = true, micOpen = false, planRevision = 1, missingMedia = 0, pendingPlays = 0 };
        foreach (var (method, path, body) in new (HttpMethod, string, object?)[]
        {
            (HttpMethod.Get, "plan", null),
            (HttpMethod.Get, $"media/{Guid.NewGuid()}", null),
            (HttpMethod.Put, "state", state),
            (HttpMethod.Put, $"plays/{Guid.NewGuid()}", play),
            (HttpMethod.Get, "inbox", null),
            (HttpMethod.Post, $"inbox/{Guid.NewGuid()}/seen", null),
            (HttpMethod.Put, $"events/{Guid.NewGuid()}", new { type = "marker", at = At(11, 0) }),
        })
        {
            using var encoder = await test.Studio.SendAsync(
                method, path, Token, r => r.Content = body is null ? null : JsonContent.Create(body));
            Assert.Equal(HttpStatusCode.Forbidden, encoder.StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await test.Admin.SendAsync(method, Prefix + path, body)).StatusCode);
        }

        Assert.Empty(await test.PlaysAsync());
    }

    /// <summary>Plugin qui n'a encore reçu aucun élément : tout peut être retiré.</summary>
    internal sealed class EmptyPlugin : IAzuraCastPluginClient
    {
        public Task DeleteItemAsync(Guid id, CancellationToken cancellationToken) =>
            throw new AzuraCastException("not_found", "Élément inconnu.");

        public Task<PluginHealth> GetHealthAsync(CancellationToken cancellationToken) => throw new AzuraCastException("unreachable", "Hors ligne.");

        public Task PutPlanAsync(BroadcastPlan plan, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task PutItemAsync(Infrastructure.AzuraCast.PlanItem item, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<PluginQueue> GetQueueAsync(CancellationToken cancellationToken) => throw new AzuraCastException("unreachable", "Hors ligne.");

        public Task<PlayPage> GetPlaysAsync(string? after, int limit, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PluginAudience> GetAudienceAsync(
            IReadOnlyList<AudienceWindow> windows, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class Test : IAsyncDisposable
    {
        private Test(PortalHost host, PortalClient admin, Guid adminId, StudioClient studio) =>
            (Host, Admin, AdminId, Studio) = (host, admin, adminId, studio);

        public PortalHost Host { get; }

        public PortalClient Admin { get; }

        public StudioClient Studio { get; }

        public Guid StationId { get; private set; }

        private Guid AdminId { get; }

        private Guid ShowId { get; set; }

        public static async Task<Test> StartAsync(string kind = "antenna_live")
        {
            var host = await PortalHost.StartAsync(
                configure: services => services.AddSingleton<IAzuraCastPluginClient>(new EmptyPlugin()));
            var (admin, adminId) = await host.AdminAsync();
            var created = await admin.PostAsync("/api/devices", new { name = "Studio 1", kind });
            var code = (await created.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("code").GetString()!;
            var studio = new StudioClient(host.Server.CreateClient());
            await studio.PairAsync(code, "1", Token);
            host.Time.Now = At(12, 0);
            var test = new Test(host, admin, adminId, studio) { ShowId = await host.AddShowAsync("Matinale") };
            await host.WithDbAsync(async db => test.StationId = await db.Stations.Select(s => s.Id).SingleAsync(Token));
            return test;
        }

        public Task WithDbAsync(Func<Infrastructure.Persistence.PortalDbContext, Task> action) => Host.WithDbAsync(action);

        public string PathOf(AudioVersion version) =>
            Host.Services.GetRequiredService<AudioStorage>().SourcePath(version);

        public byte[] Bytes(AudioVersion version) => File.ReadAllBytes(PathOf(version));

        /// <summary>Son de 30 s déjà vérifié. Le contenu importe peu ici, seule l'empreinte compte.</summary>
        public async Task<AudioVersion> AddSoundAsync(string title, string kind = AudioKind.Spot)
        {
            var bytes = RandomNumberGenerator.GetBytes(4096);
            var asset = new AudioAsset
            {
                StationId = StationId,
                OwnerId = AdminId,
                Kind = kind,
                Title = title,
                Status = AudioStatus.Ready,
            };
            var version = new AudioVersion
            {
                AssetId = asset.Id,
                Number = 1,
                Origin = AudioOrigin.Upload,
                FileId = Guid.CreateVersion7(),
                OriginalName = "son.mp3",
                SizeBytes = bytes.Length,
                Format = "mp3",
                DurationMs = 30_000,
                Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)),
            };
            version.AzuracastMediaId = version.Id.ToString("N");
            await File.WriteAllBytesAsync(PathOf(version), bytes, Token);
            await WithDbAsync(async db =>
            {
                db.AudioAssets.Add(asset);
                db.AudioVersions.Add(version);
                await db.SaveChangesAsync(Token);
            });
            return version;
        }

        public Task<Guid> PublishAsync(DateTimeOffset dueAt, params AudioVersion[] sounds) =>
            PublishAsync(dueAt, PlayoutSource.AdBreak, sounds);

        public async Task<Guid> PublishAsync(DateTimeOffset dueAt, string source, params AudioVersion[] sounds)
        {
            var id = Guid.Empty;
            await WithPlanAsync(async plan => id = (await plan.PublishAsync(
                StationId, Request(dueAt, sounds) with { Source = source }, Token)).Item.Id);
            return id;
        }

        public static PlayoutRequest Request(DateTimeOffset dueAt, params AudioVersion[] sounds) => new(
            PlayoutSource.AdBreak, "Écran", dueAt, dueAt.AddMinutes(15), PlayoutMode.Soft,
            [.. sounds.Select(s => new PlayoutSound(
                s.AzuracastMediaId!, $"Son {s.Id}", "Station", TimeSpan.FromSeconds(30), s.Id))]);

        public async Task WithPlanAsync(Func<PlayoutPlan, Task> action)
        {
            await using var scope = Host.Services.CreateAsyncScope();
            await action(scope.ServiceProvider.GetRequiredService<PlayoutPlan>());
        }

        public async Task<Guid> AddSegmentAsync(Guid itemId, AudioVersion version, string intro)
        {
            var segment = new Segment
            {
                StationId = StationId,
                ShowId = ShowId,
                AuthorId = AdminId,
                SubmittedById = AdminId,
                AudioAssetId = version.AssetId,
                ApprovedVersionId = version.Id,
                Title = "Chronique",
                Intro = intro,
                DueAt = At(14, 0),
                WindowEnd = At(14, 15),
                Mode = PlayoutMode.Soft,
                Status = SegmentStatus.Scheduled,
                PlayoutItemId = itemId,
            };
            await WithDbAsync(async db =>
            {
                db.Segments.Add(segment);
                await db.SaveChangesAsync(Token);
            });
            return segment.Id;
        }

        public Task PushPlanAsync() => HandleAsync(PlanPusher.Type);

        public async Task HandleAsync(string type)
        {
            await using var scope = Host.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredKeyedService<IJobHandler>(type)
                .HandleAsync(new Job { Type = type, Payload = "{}" }, Token);
        }

        public async Task<StudioAlert> AlertAsync(Guid id)
        {
            StudioAlert? alert = null;
            await WithDbAsync(async db => alert = await db.StudioAlerts.AsNoTracking().SingleAsync(a => a.Id == id, Token));
            return alert!;
        }

        public async Task<JsonElement> OnAirAsync()
        {
            using var response = await Admin.SendAsync(HttpMethod.Get, "/api/on-air", null);
            return (await response.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("studio");
        }

        /// <summary>Juge les éléments, le journal d'AzuraCast étant à jour.</summary>
        public async Task SettleAsync()
        {
            await WithDbAsync(async db =>
            {
                await db.PlayCursors.Where(c => c.Source == PlayCollector.Source).ExecuteDeleteAsync(Token);
                db.PlayCursors.Add(new PlayCursor
                {
                    StationId = StationId,
                    Source = PlayCollector.Source,
                    LastSuccessAt = Host.Time.Now,
                });
                await db.SaveChangesAsync(Token);
            });
            await using var scope = Host.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredKeyedService<IJobHandler>(PlanSettler.Type)
                .HandleAsync(new Job { Type = PlanSettler.Type, Payload = "{}" }, Token);
        }

        public async Task<int> CountJobsAsync(string type)
        {
            var count = 0;
            await WithDbAsync(async db => count = await db.Jobs.CountAsync(j => j.Type == type, Token));
            return count;
        }

        public async Task<PlayoutItem> ItemAsync(Guid id)
        {
            PlayoutItem? item = null;
            await WithDbAsync(async db => item = await db.PlayoutItems.AsNoTracking()
                .Include(i => i.Media.OrderBy(m => m.Position)).SingleAsync(i => i.Id == id, Token));
            return item!;
        }

        public async Task<List<Play>> PlaysAsync()
        {
            List<Play> plays = [];
            await WithDbAsync(async db => plays = await db.Plays.AsNoTracking().ToListAsync(Token));
            return plays;
        }

        public ValueTask DisposeAsync() => Host.DisposeAsync();
    }
}
