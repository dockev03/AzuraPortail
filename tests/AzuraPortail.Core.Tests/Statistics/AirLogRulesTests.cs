using AzuraPortail.Core.Documents;
using AzuraPortail.Core.Statistics;
using Xunit;

namespace AzuraPortail.Core.Tests.Statistics;

/// <summary>Relevé des titres (PIL-03).</summary>
public sealed class AirLogRulesTests
{
    private static readonly AirLogWords _words = new("Direct", "H24", "oui", "non", "Musique", "Habillage", "Prouvé", "Déclaré", f => f);

    private static AirLogLine Line(string title, double seconds, Guid? track = null) => new()
    {
        Start = new(2026, 6, 10, 7, 0, 0, TimeSpan.FromHours(2)),
        End = new DateTimeOffset(2026, 6, 10, 7, 0, 0, TimeSpan.FromHours(2)).AddSeconds(seconds),
        Title = title,
        Artist = "Groupe",
        Duration = TimeSpan.FromSeconds(seconds),
        TrackId = track,
    };

    private static AirLogLayout Layout(string grouping, params AirLogColumn[] columns) => new(
        columns, grouping, AirLogSeparator.Semicolon, AirLogDateFormat.French, AirLogDurationFormat.Clock, true);

    [Theory]
    [InlineData(79, true)]
    [InlineData(80, false)]
    public void A_track_is_cut_under_four_fifths_of_its_air_time(int seconds, bool expected) =>
        Assert.Equal(expected, AirLogRules.IsCut(TimeSpan.FromSeconds(seconds), 100_000));

    [Fact]
    public void Plays_of_a_track_add_up_and_unknown_sounds_stay_apart()
    {
        var track = Guid.NewGuid();

        var lines = AirLogRules.ByTitle(
            [Line("Un", 200, track), Line("Un", 100, track), Line(string.Empty, 10), Line(string.Empty, 10)]);

        Assert.Equal(3, lines.Count);
        var one = lines.Single(l => l.Title == "Un");
        Assert.Equal((2, TimeSpan.FromSeconds(300)), (one.Count, one.Duration));
        Assert.Null(one.Start);
    }

    [Theory]
    [InlineData(AirLogDurationFormat.Clock, "25:01:05")]
    [InlineData(AirLogDurationFormat.Seconds, "90065")]
    public void A_cumulated_duration_goes_past_a_day(string format, string expected) =>
        Assert.Equal(expected, AirLogRules.Length(TimeSpan.FromSeconds(90064.6), format));

    [Theory]
    [InlineData(AirLogField.StartTime, "07:00:00")]
    [InlineData(AirLogField.Date, "10/06/2026")]
    [InlineData(AirLogField.UtcOffset, "UTC+02:00")]
    [InlineData(AirLogField.Missing, "composer, isrc, label")]
    public void A_cell_shows_the_local_time_and_what_is_missing(string field, string expected) =>
        Assert.Equal(expected, AirLogRules.Cell(
            new(field, "x"), Line("Un", 60), Layout(AirLogGrouping.Play), _words));

    [Theory]
    [InlineData(AirLogGrouping.Play, AirLogField.Title, null, true)]
    [InlineData(AirLogGrouping.Play, AirLogField.Count, null, false)]
    [InlineData(AirLogGrouping.Title, AirLogField.StartTime, null, false)]
    [InlineData(AirLogGrouping.Title, AirLogField.TotalDuration, null, true)]
    [InlineData(AirLogGrouping.Play, AirLogField.Text, "12345", true)]
    [InlineData(AirLogGrouping.Play, AirLogField.Text, null, false)]
    [InlineData(AirLogGrouping.Play, "password", null, false)]
    public void A_layout_only_takes_fields_that_make_sense(
        string grouping, string field, string? value, bool expected) =>
        Assert.Equal(expected, Layout(grouping, new AirLogColumn(field, "En-tête", value)).IsValid());

    [Fact]
    public void A_csv_keeps_negative_numbers_and_disarms_formulas() =>
        Assert.Equal(
            "\"-1,5\",\"'-1+2\",\"'=1\"\r\n", Csv.Line(',', ["-1,5", "-1+2", "=1"]));
}
