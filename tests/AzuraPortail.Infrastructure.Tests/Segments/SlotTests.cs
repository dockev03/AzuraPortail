using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Segments;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using AzuraPortail.Infrastructure.Segments;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests.Segments;

/// <summary>Expiration (CHR-04), créneau vide et son de secours (CHR-05).</summary>
public sealed partial class SegmentTests
{
    [Fact]
    public async Task Empty_slot_warns_members_then_managers_once()
    {
        await using var test = await Test.StartAsync();
        await test.SlotAsync(new(16, 0), PlayoutMode.Soft, tolerance: 15); // 14:00 UTC
        await test.WatchAsync(At(12, 59));
        Assert.Empty(await test.RecipientsAsync());

        await test.WatchAsync(At(13, 0));
        await test.WatchAsync(At(13, 1));
        Assert.Equal(["author", "host"], await test.RecipientsAsync());

        await test.WatchAsync(At(13, 30));
        await test.WatchAsync(At(13, 31));
        Assert.Equal(["admin", "author", "host", "manager"], await test.RecipientsAsync());
    }

    [Fact]
    public async Task Approved_sound_prevents_the_alert_and_a_waiting_one_only_warns_its_author()
    {
        await using var test = await Test.StartAsync();
        await test.SlotAsync(new(16, 0), PlayoutMode.Soft, tolerance: 15);
        var segment = await test.CreateAsync(test.Author, await test.SoundAsync(test.Author), new(16, 0));

        await test.WatchAsync(At(13, 0));
        Assert.Equal(["author"], await test.RecipientsAsync());

        await test.ApproveAsync(test.Manager, segment.Id);
        await test.WatchAsync(At(13, 30));
        Assert.Equal(["author"], await test.RecipientsAsync());
    }

    [Fact]
    public async Task Show_without_members_warns_managers_at_once()
    {
        await using var test = await Test.StartAsync();
        await test.SlotAsync(new(16, 0), PlayoutMode.Soft, tolerance: 15);
        await test.WithDbAsync(db => db.RoleGrants.Where(g => g.ShowId != null).ExecuteDeleteAsync(Token));

        await test.WatchAsync(At(13, 0));

        Assert.Equal(["admin", "manager"], await test.RecipientsAsync());
    }

    [Fact]
    public async Task Fallback_is_planned_ahead_replaced_by_the_segment_and_put_back()
    {
        await using var test = await Test.StartAsync(ReviewMode.Direct);
        var slot = await test.SlotAsync(new(16, 0), PlayoutMode.Soft, tolerance: 15);
        await test.FallbackAsync(slot, await test.SoundAsync(test.Manager, "Secours"));

        await test.WatchAsync(At(12, 1));
        var fallback = Assert.Single(await test.ItemsAsync());
        Assert.Equal((PlayoutSource.Fallback, PlayoutStatus.Planned, At(14, 0), At(14, 15)),
            (fallback.Source, fallback.Status, fallback.DueAt, fallback.WindowEnd));

        var segment = await test.CreateAsync(test.Author, await test.SoundAsync(test.Author), new(16, 0));
        await test.SendAsync();
        await test.WatchAsync(At(12, 2));

        var replaced = Assert.Single(await test.ItemsAsync());
        Assert.Equal((fallback.Id, PlayoutSource.Segment), (replaced.Id, replaced.Source));
        Assert.Equal(replaced.Id, (await test.SegmentAsync(segment.Id)).PlayoutItemId);

        Assert.Null(await test.WithServiceAsync(s => s.WithdrawAsync(test.Author, segment.Id, Token)));
        await test.WatchAsync(At(12, 3));

        var again = Assert.Single(await test.ItemsAsync(), i => i.Status != PlayoutStatus.Cancelled);
        Assert.Equal(PlayoutSource.Fallback, again.Source);
    }

    [Fact]
    public async Task Fallback_already_started_stays_alone()
    {
        await using var test = await Test.StartAsync(ReviewMode.Direct);
        var slot = await test.SlotAsync(new(16, 0), PlayoutMode.Soft, tolerance: 15);
        await test.FallbackAsync(slot, await test.SoundAsync(test.Manager, "Secours"));
        await test.WatchAsync(At(12, 1));
        var segment = await test.CreateAsync(test.Author, await test.SoundAsync(test.Author), new(16, 0));
        await test.SendPlanAsync();
        test.SetNow(At(14, 5));
        test.Simulator.Station.Read(s => s.Library); // La station rattrape l’heure.

        await test.SendAsync();

        var item = Assert.Single(await test.ItemsAsync());
        Assert.Equal(PlayoutSource.Fallback, item.Source);
        Assert.Null((await test.SegmentAsync(segment.Id)).PlayoutItemId);
    }

    [Fact]
    public async Task Without_fallback_nothing_is_planned()
    {
        await using var test = await Test.StartAsync();
        await test.SlotAsync(new(16, 0), PlayoutMode.Soft, tolerance: 15);

        await test.WatchAsync(At(12, 1));

        Assert.Empty(await test.ItemsAsync());
    }

    [Theory]
    [InlineData("2027-03-28", "2027-03-28T01:00:00Z")]
    [InlineData("2026-10-25", "2026-10-25T00:30:00Z")]
    public async Task Fallback_follows_time_changes(string date, string utc)
    {
        await using var test = await Test.StartAsync();
        var day = DateOnly.Parse(date, null);
        var slot = await test.SlotAsync(new(2, 30), PlayoutMode.Soft, tolerance: 15, day.DayOfWeek);
        await test.FallbackAsync(slot, await test.SoundAsync(test.Manager, "Secours"));
        var expected = DateTimeOffset.Parse(utc, null);

        await test.WatchAsync(expected.AddHours(-2));

        Assert.Equal(expected, Assert.Single(await test.ItemsAsync()).DueAt);
    }

    [Fact]
    public async Task Expiry_shortens_the_window_and_refuses_later_times()
    {
        await using var test = await Test.StartAsync(ReviewMode.Direct);
        var sound = await test.SoundAsync(test.Author);
        await test.ExpireSoundAsync(sound, At(13, 5));
        var segment = await test.CreateAsync(test.Author, sound, new(15, 0));
        await test.SendAsync();

        var later = await test.WithServiceAsync(
            s => s.CreateAsync(test.Author, test.Request(sound, new(16, 0)), Token));

        var item = await test.ItemAsync((await test.SegmentAsync(segment.Id)).PlayoutItemId!.Value);
        Assert.Equal(At(13, 5), item.WindowEnd);
        Assert.Equal(SegmentErrors.SoundExpired, later.Error);
    }

    [Fact]
    public async Task Shortened_expiry_takes_the_segment_off_the_plan()
    {
        await using var test = await Test.StartAsync(ReviewMode.Direct);
        var sound = await test.SoundAsync(test.Author);
        var segment = await test.CreateAsync(test.Author, sound, new(15, 0));
        await test.SendAsync();
        var itemId = (await test.SegmentAsync(segment.Id)).PlayoutItemId!.Value;

        await test.ChangeExpiryAsync(test.Manager, sound, At(12, 30));

        Assert.Equal(SegmentStatus.Expired, (await test.SegmentAsync(segment.Id)).Status);
        Assert.Equal(PlayoutStatus.Cancelled, (await test.ItemAsync(itemId)).Status);
        Assert.Equal(["author"], await test.RecipientsAsync("segment.expired"));
    }

    [Fact]
    public async Task Sound_expiring_before_approval_marks_the_segment()
    {
        await using var test = await Test.StartAsync();
        var sound = await test.SoundAsync(test.Author);
        await test.ExpireSoundAsync(sound, At(13, 5));
        var segment = await test.CreateAsync(test.Author, sound, new(15, 0));

        await test.WatchAsync(At(13, 6));

        Assert.Equal(SegmentStatus.Expired, (await test.SegmentAsync(segment.Id)).Status);
    }

    private sealed partial class Test
    {
        public void SetNow(DateTimeOffset now) => _host.Time.Now = Simulator.Time.Now = now;

        public async Task WatchAsync(DateTimeOffset now)
        {
            SetNow(now);
            await HandleAsync(SlotWatcher.Type);
        }

        public Task SendPlanAsync() => HandleAsync(PlanPusher.Type);

        public Task<List<string>> RecipientsAsync(string type = "slot.empty") => WithDbAsync(db => db.Notifications
            .Where(n => n.Type == type)
            .Join(db.Users, n => n.UserId, u => u.Id, (_, u) => u.Name)
            .OrderBy(name => name)
            .ToListAsync(Token));

        public Task<List<PlayoutItem>> ItemsAsync() => WithDbAsync(db => db.PlayoutItems.AsNoTracking()
            .Include(i => i.Media).OrderBy(i => i.CreatedAt).ToListAsync(Token));

        public Task FallbackAsync(Guid slotId, Guid soundId) => WithDbAsync(async db =>
        {
            var slot = await db.SegmentSlots.SingleAsync(s => s.Id == slotId, Token);
            slot.FallbackVersionId = await db.AudioAssets.Where(a => a.Id == soundId)
                .Select(a => a.CurrentVersionId).SingleAsync(Token);
            return await db.SaveChangesAsync(Token);
        });

        public Task ExpireSoundAsync(Guid soundId, DateTimeOffset at) => WithDbAsync(async db =>
        {
            var asset = await db.AudioAssets.SingleAsync(a => a.Id == soundId, Token);
            asset.ExpiresAt = at;
            return await db.SaveChangesAsync(Token);
        });

        public async Task ChangeExpiryAsync(SegmentActor actor, Guid soundId, DateTimeOffset at)
        {
            await ExpireSoundAsync(soundId, at);
            var asset = await WithDbAsync(db => db.AudioAssets.AsNoTracking().SingleAsync(a => a.Id == soundId, Token));
            await WithServiceAsync(async s =>
            {
                await s.ExpiryChangedAsync(actor, asset, Token);
                return 0;
            });
        }
    }
}
