using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Time;
using Xunit;

namespace AzuraPortail.Core.Tests.Ads;

public sealed class AdBreakRulesTests
{
    private const int Every = 0b111_1111;

    private static readonly IReadOnlyList<DayWindow> Alcohol = AdSectorDefaults.Forbidden(AdSectorDefaults.Alcohol);

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static StationClock Clock(string now = "2026-01-01T00:00:00Z") =>
        StationClock.TryCreate("Europe/Paris", new FixedTime(DateTimeOffset.Parse(now, null)))!;

    private static bool Forbidden(string date, string time, int minutes)
    {
        var clock = Clock();
        var due = clock.Resolve(DateOnly.ParseExact(date, "yyyy-MM-dd"), TimeOnly.ParseExact(time, "HH:mm")).Utc;
        return AdBreakRules.IsForbidden(Alcohol, due, due.AddMinutes(minutes), clock);
    }

    [Theory]
    // Jeudi : permis jusqu'à 17h, l'écran entier devant finir avant.
    [InlineData("2026-06-11", "16:55", 5, false)]
    [InlineData("2026-06-11", "16:55", 6, true)]
    [InlineData("2026-06-11", "17:00", 1, true)]
    [InlineData("2026-06-11", "00:00", 3, false)]
    // Mercredi : permis jusqu'à 7h seulement.
    [InlineData("2026-06-10", "06:55", 5, false)]
    [InlineData("2026-06-10", "06:55", 6, true)]
    [InlineData("2026-06-10", "12:00", 1, true)]
    // Passage de minuit : le mardi soir est interdit, le mercredi de nuit permis.
    [InlineData("2026-06-09", "23:59", 1, true)]
    // Changements d'heure : la limite reste à 17h, heure de la station.
    [InlineData("2026-03-29", "16:59", 1, false)]
    [InlineData("2026-03-29", "17:00", 1, true)]
    [InlineData("2026-10-25", "16:59", 1, false)]
    [InlineData("2026-10-25", "17:00", 1, true)]
    public void Alcohol_is_judged_on_the_whole_possible_airing(string date, string time, int minutes, bool refused) =>
        Assert.Equal(refused, Forbidden(date, time, minutes));

    [Fact]
    public void A_forbidden_range_holds_through_both_clock_changes()
    {
        IReadOnlyList<DayWindow> early = [new(Every, new TimeOnly(0, 0), new TimeOnly(3, 0))];
        var clock = Clock();
        // 25 octobre : 2h revient deux fois, les deux sont interdites (3 h réelles au total depuis 0h : 4).
        var start = clock.Resolve(new DateOnly(2026, 10, 25), new TimeOnly(0, 0)).Utc;
        Assert.True(AdBreakRules.IsForbidden(early, start.AddHours(3), start.AddHours(3).AddMinutes(1), clock));
        Assert.False(AdBreakRules.IsForbidden(early, start.AddHours(4), start.AddHours(4).AddMinutes(1), clock));
        // 29 mars : l'heure de 2h n'existe pas, la plage finit 2 h réelles après minuit.
        var spring = clock.Resolve(new DateOnly(2026, 3, 29), new TimeOnly(0, 0)).Utc;
        Assert.False(AdBreakRules.IsForbidden(early, spring.AddHours(2), spring.AddHours(2).AddMinutes(1), clock));
    }

    [Theory]
    [InlineData("10:00", 180, "10:03", 60, false)]
    [InlineData("10:00", 181, "10:03", 60, true)]
    [InlineData("10:03", 60, "10:00", 181, true)]
    public void Screens_overlap_on_their_maximum_duration(string a, int aSeconds, string b, int bSeconds, bool expected) =>
        Assert.Equal(expected, AdBreakRules.Overlap(
            Every, TimeOnly.ParseExact(a, "HH:mm"), aSeconds, Every, TimeOnly.ParseExact(b, "HH:mm"), bSeconds));

    [Fact]
    public void Overlap_wraps_around_the_week_and_ignores_other_days()
    {
        var saturday = 1 << (int)DayOfWeek.Saturday;
        var sunday = 1 << (int)DayOfWeek.Sunday;
        Assert.True(AdBreakRules.Overlap(saturday, new TimeOnly(23, 59), 120, sunday, new TimeOnly(0, 0), 60));
        Assert.False(AdBreakRules.Overlap(sunday, new TimeOnly(8, 0), 120, saturday, new TimeOnly(8, 0), 120));
    }

    [Theory]
    [InlineData(PlayoutMode.Soft, 0, true)]
    [InlineData(PlayoutMode.Strict, 0, false)]
    [InlineData(PlayoutMode.Strict, 1, true)]
    [InlineData(PlayoutMode.Soft, 61, false)]
    public void A_strict_screen_needs_a_window(string mode, int tolerance, bool valid) =>
        Assert.Equal(valid, AdBreakRules.IsValid(Every, new TimeOnly(8, 0), mode, tolerance, 120));

    [Fact]
    public void Capacity_counts_the_screens_still_usable()
    {
        // Lundi 1er juin 2026, 9h à Paris : l'écran de 8h du jour est passé.
        var clock = Clock("2026-06-01T07:00:00Z");
        IReadOnlyList<DayWindow> mornings = [new(Every, new TimeOnly(7, 0), new TimeOnly(9, 0))];
        AdScreen Screen(int hour, int minute = 0) => new(
            Every, new TimeOnly(hour, minute), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(2),
            TimeSpan.FromSeconds(100));
        IReadOnlyList<AdScreen> screens = [Screen(8), Screen(12)];
        int Count(IReadOnlyList<DayWindow> forbidden, int spotSeconds) => AdBreakRules.Capacity(
            new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 7), mornings, screens, forbidden,
            TimeSpan.FromSeconds(spotSeconds), clock);

        // 8h du 2 au 7 ; 12h est hors des tranches de la campagne.
        Assert.Equal(6, Count([], 30));
        // Spot trop long pour l'écran, jingles déduits.
        Assert.Equal(0, Count([], 101));
        // La règle du mercredi retire le 3 juin.
        Assert.Equal(5, Count(Alcohol, 30));
    }
}
