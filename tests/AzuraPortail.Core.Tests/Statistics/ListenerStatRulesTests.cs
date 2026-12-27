using AzuraPortail.Core.Statistics;
using AzuraPortail.Core.Supervision;
using AzuraPortail.Core.Time;
using Xunit;

namespace AzuraPortail.Core.Tests.Statistics;

/// <summary>Historique d'audience (PIL-06).</summary>
public sealed class ListenerStatRulesTests
{
    private static readonly DateTimeOffset _start = new(2026, 6, 9, 0, 0, 0, TimeSpan.Zero);

    private static readonly StatWindow[] _hour = [new(_start, _start.AddHours(1))];

    private static List<AudiencePoint> Points(double fromMinute, int count, int listeners) =>
        [.. Enumerable.Range(0, count).Select(i => new AudiencePoint(
            _start.AddMinutes(fromMinute).AddSeconds(30 * i), listeners))];

    [Theory]
    [InlineData(StatSpan.Day, "2026-06-10", "2026-06-10", "2026-06-11")]
    [InlineData(StatSpan.Week, "2026-06-08", "2026-06-08", "2026-06-15")] // lundi
    [InlineData(StatSpan.Week, "2026-06-14", "2026-06-08", "2026-06-15")] // dimanche
    [InlineData(StatSpan.Week, "2027-01-01", "2026-12-28", "2027-01-04")] // à cheval sur l'année
    [InlineData(StatSpan.Month, "2026-12-31", "2026-12-01", "2027-01-01")]
    public void Each_span_has_its_bounds(string span, string date, string start, string next)
    {
        var first = StatSpan.StartOf(span, DateOnly.Parse(date, null));

        Assert.Equal(DateOnly.Parse(start, null), first);
        Assert.Equal(DateOnly.Parse(next, null), StatSpan.Next(span, first));
    }

    [Theory]
    [InlineData(StatSpan.Day, "2026-06-10", "2025-06-11")] // un mercredi face à un mercredi
    [InlineData(StatSpan.Day, "2028-02-29", "2027-03-02")] // 29 février
    [InlineData(StatSpan.Week, "2026-12-28", "2025-12-29")] // semaine 53 : toujours un lundi
    [InlineData(StatSpan.Week, "2026-01-05", "2025-01-06")]
    [InlineData(StatSpan.Month, "2028-02-01", "2027-02-01")]
    public void The_year_before_keeps_the_day_of_the_week_or_the_month(string span, string start, string expected)
    {
        var before = StatSpan.YearBefore(span, DateOnly.Parse(start, null));

        Assert.Equal(DateOnly.Parse(expected, null), before);
        Assert.Equal(before, StatSpan.StartOf(span, before));
    }

    [Fact]
    public void Periods_touching_the_dates_are_listed_from_their_first_day() => Assert.Equal(
        [new(2025, 12, 29), new(2026, 1, 5)],
        StatSpan.Starts(StatSpan.Week, new(2026, 1, 1), new(2026, 1, 5)));

    [Theory]
    [InlineData(true, StatCause.Expired, true, true, StatCause.Expired)]
    [InlineData(true, null, true, false, StatCause.Pending)] // le studio peut encore renvoyer ses passages
    [InlineData(true, null, true, true, StatCause.NoRecord)]
    [InlineData(true, StatCause.Purged, true, true, StatCause.NoRecord)]
    [InlineData(false, null, true, true, StatCause.Pending)] // collecte en retard
    [InlineData(false, null, false, true, StatCause.NoRecord)] // avant le début de l'historique
    [InlineData(false, null, false, false, StatCause.Pending)]
    public void A_period_without_a_row_is_never_guessed(
        bool isCollected, string? stationCause, bool isInHistory, bool isSettled, string expected) =>
        Assert.Equal(expected, ListenerStatRules.Absence(isCollected, stationCause, isInHistory, isSettled));

    [Fact]
    public void Windows_are_cut_to_the_period_joined_and_rounded_to_the_second()
    {
        var windows = ListenerStatRules.Clip(
            [
                new(_start.AddMinutes(30), _start.AddMinutes(40)),
                new(_start.AddMinutes(-10), _start.AddMinutes(10).AddMilliseconds(700)),
                new(_start.AddMinutes(40), _start.AddMinutes(90)),
                new(_start.AddHours(3), _start.AddHours(4)),
                new(_start.AddMinutes(20), _start.AddMinutes(20).AddMilliseconds(200)),
            ],
            _start,
            _start.AddHours(1));

        Assert.Equal(
            [new(_start, _start.AddMinutes(10)), new(_start.AddMinutes(30), _start.AddHours(1))], windows);
    }

    [Fact]
    public void Coverage_is_the_share_of_the_samples_taken()
    {
        Assert.Equal(1, ListenerStatRules.Coverage(Points(0, 120, 3), _hour));
        Assert.Equal(0.5, ListenerStatRules.Coverage(Points(0, 60, 3), _hour));
        Assert.Equal(0, ListenerStatRules.Coverage([], _hour));
    }

    [Fact]
    public void A_zero_is_kept_only_when_it_is_proven()
    {
        var before = _start.AddDays(-1);

        Assert.Null(ListenerStatRules.Doubt(Points(0, 120, 0), _hour, before, 0, 1));
        Assert.Equal(StatCause.Unproven, ListenerStatRules.Doubt(Points(0, 60, 0), _hour, before, 0, 0.5));
        // Portail arrêté : les écoutes trouvées restent vraies, la couverture dit qu'on ne peut pas les confirmer.
        Assert.Null(ListenerStatRules.Doubt([], _hour, before, 4, 0));
    }

    [Fact]
    public void Listeners_seen_before_the_oldest_kept_connection_mean_it_was_erased()
    {
        // « analytics » coupé puis remis à la demi-heure : la première moitié est perdue.
        Assert.Equal(
            StatCause.Purged, ListenerStatRules.Doubt(Points(0, 120, 3), _hour, _start.AddMinutes(30), 5, 1));
        Assert.Equal(StatCause.Purged, ListenerStatRules.Doubt(Points(0, 120, 3), _hour, null, 0, 1));
        // Premier auditeur de la station à la demi-heure : personne avant, rien n'est perdu.
        Assert.Null(ListenerStatRules.Doubt(
            [.. Points(0, 60, 0), .. Points(30, 60, 2)], _hour, _start.AddMinutes(30), 5, 1));
    }

    [Theory]
    [InlineData(60, "2026-04-13")] // effacé jusqu'au 11 avril à 14 h, soirée du 11 entamée
    [InlineData(0, "2025-06-11")] // sans limite : un an au plus
    public void Only_days_azuracast_still_holds_whole_are_asked_for(int keepDays, string expected)
    {
        var clock = StationClock.TryCreate("Europe/Paris", new Fixed())!;

        Assert.Equal(DateOnly.Parse(expected, null), ListenerStatRules.FirstKept(clock, keepDays, 366));
    }

    [Theory]
    [InlineData(true, 60, null)]
    [InlineData(true, 0, null)]
    [InlineData(true, 14, ComponentReasons.AudienceShort)]
    [InlineData(false, 60, ComponentReasons.AudienceOff)]
    [InlineData(null, 0, ComponentReasons.PluginOutdated)]
    public void Settings_that_lose_the_history_are_reported(bool? collects, int keepDays, string? reason) =>
        Assert.Equal(reason, SupervisionRules.Audience(collects, keepDays).Reason);

    private sealed class Fixed : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);
    }
}
