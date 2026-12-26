using AzuraPortail.Core.Music;
using AzuraPortail.Core.Time;
using Xunit;

namespace AzuraPortail.Core.Tests.Music;

/// <summary>MUS-05 : parts, tranches et prévision.</summary>
public sealed class QuotaTests
{
    [Fact]
    public void Instrumentals_leave_the_count_and_unknown_languages_give_a_range()
    {
        var mix = new[] { "fr", "fr", "en", null, "zxx" }
            .Aggregate(default(LanguageMix), (sum, language) => sum + LanguageMix.Of(language));

        Assert.Equal((4d, 0.5, 0.75), (mix.Counted, mix.Share, mix.HighShare));
        Assert.Null(LanguageMix.Of("zxx").Share);
    }

    [Theory]
    [InlineData("2026-06-08T06:29:00", null)] // Lundi, avant.
    [InlineData("2026-06-08T06:30:00", "2026-06-08")]
    [InlineData("2026-06-08T22:30:00", null)] // Fin exclue.
    [InlineData("2026-06-09T06:30:00", null)] // Mardi : hors tranche.
    public void A_slot_keeps_its_days_and_hours(string moment, string? day)
    {
        var window = new QuotaWindow(1, new(6, 30), new(22, 30));

        Assert.Equal(day, window.DayOf(Local(moment))?.ToString("yyyy-MM-dd", null));
    }

    [Theory]
    [InlineData("2026-06-08T23:00:00", "2026-06-08")]
    [InlineData("2026-06-09T01:59:00", "2026-06-08")] // La nuit du lundi.
    [InlineData("2026-06-09T02:00:00", null)]
    [InlineData("2026-06-09T23:00:00", null)]
    public void A_slot_over_midnight_belongs_to_the_day_it_starts(string moment, string? day)
    {
        var window = new QuotaWindow(1, new(22, 0), new(2, 0));

        Assert.Equal(day, window.DayOf(Local(moment))?.ToString("yyyy-MM-dd", null));
    }

    [Fact]
    public void Midnight_as_an_end_means_the_end_of_the_day()
    {
        var window = new QuotaWindow(QuotaSlot.AllDays, new(20, 0), TimeOnly.MinValue);

        Assert.NotNull(window.DayOf(Local("2026-06-08T23:59:00")));
        Assert.Null(window.DayOf(Local("2026-06-09T00:00:00")));
        var day = new DateOnly(2026, 6, 8);
        Assert.Equal(16, window.Moments(day, day).Count());
        Assert.Equal(96, QuotaWindow.Always.Moments(day, day).Count());
    }

    [Theory]
    [InlineData("2026-03-29T00:59:00Z", false)] // 1 h 59 locale, avant le saut.
    [InlineData("2026-03-29T01:00:00Z", true)] // 3 h locale.
    [InlineData("2026-10-25T00:30:00Z", false)] // 2 h 30, première fois.
    [InlineData("2026-10-25T02:00:00Z", true)] // 3 h, après l'heure répétée.
    public void A_play_is_placed_by_the_station_clock_across_time_changes(string utc, bool inside)
    {
        var clock = StationClock.TryCreate("Europe/Paris", TimeProvider.System)!;
        var local = clock.ToLocal(DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture));
        var window = new QuotaWindow(QuotaSlot.AllDays, new(3, 0), new(4, 0));

        Assert.Equal(inside, window.DayOf(local.DateTime) is not null);
    }

    [Fact]
    public void The_forecast_weighs_each_playlist_then_each_title()
    {
        // Poids 3 : tout en français. Poids 1 : un titre sur deux.
        var share = Forecast(
            [Entry(3, new(2, 0, 0, 0)), Entry(1, new(5, 5, 0, 0))], "2026-06-08T10:00:00").Share;

        Assert.Equal(0.875, share!.Value, 6);
    }

    [Fact]
    public void A_scheduled_playlist_takes_over_during_its_hours_only()
    {
        var night = Entry(1, new(0, 1, 0, 0), new PlaylistSchedule(2200, 200, [1]));
        RotationEntry[] entries = [Entry(3, new(1, 0, 0, 0)), night];

        Assert.Equal(1, Forecast(entries, "2026-06-08T10:00:00").Share);
        Assert.Equal(0, Forecast(entries, "2026-06-08T23:00:00").Share);
        Assert.Equal(0, Forecast(entries, "2026-06-09T01:00:00").Share);
        Assert.Equal(1, Forecast(entries, "2026-06-09T23:00:00").Share);
    }

    [Fact]
    public void Disabled_jingle_and_special_playlists_are_not_forecast()
    {
        var disabled = Entry(25, new(0, 1, 0, 0));
        disabled.Playlist.Enabled = false;
        var jingle = Entry(25, new(0, 1, 0, 0));
        jingle.Playlist.Jingle = true;
        var periodic = Entry(25, new(0, 1, 0, 0));
        periodic.Playlist.Type = "once_per_x_songs";
        var interrupting = Entry(25, new(0, 1, 0, 0));
        interrupting.Playlist.Options = ["interrupt"];

        var mix = Forecast(
            [Entry(1, new(1, 0, 0, 0)), disabled, jingle, periodic, interrupting], "2026-06-08T10:00:00");

        Assert.Equal(1, mix.Share);
        Assert.False(Rotation.IsForecast(periodic.Playlist));
        Assert.False(Rotation.IsForecast(interrupting.Playlist));
    }

    [Theory]
    [InlineData(true, new[] { 2 }, new int[0], new[] { 3 }, new int[0])] // Entre dans sa playlist.
    [InlineData(true, new[] { 3 }, new int[0], new int[0], new int[0])]
    [InlineData(false, new[] { 3, 2 }, new int[0], new int[0], new[] { 3 })] // En sort.
    [InlineData(true, new int[0], new[] { 3 }, new int[0], new int[0])] // Déjà là par son dossier.
    [InlineData(false, new int[0], new[] { 3 }, new int[0], new int[0])] // Un dossier ne se retire pas.
    public void The_category_dictates_the_playlist(
        bool inCategory, int[] direct, int[] folder, int[] add, int[] remove)
    {
        var category = Guid.CreateVersion7();
        var change = FeedChange.For(inCategory ? category : null, direct, folder, [new(3, category)]);

        Assert.Equal(add, change.Add);
        Assert.Equal(remove, change.Remove);
    }

    private static DateTime Local(string value) =>
        DateTime.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

    private static LanguageMix Forecast(RotationEntry[] entries, string moment) =>
        Rotation.Forecast(entries, [Local(moment)]);

    private static RotationEntry Entry(int weight, LanguageMix songs, params PlaylistSchedule[] schedule) => new(
        new Playlist
        {
            StationId = Guid.Empty,
            AzuraCastId = 1,
            Name = "p",
            Weight = weight,
            Enabled = true,
            Schedule = [.. schedule],
        },
        songs);
}
