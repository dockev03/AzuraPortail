using System.Text;
using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Plays;
using Xunit;

namespace AzuraPortail.Core.Tests.Ads;

public sealed class AdReportRulesTests
{
    private static readonly DateTimeOffset _at = new(2026, 6, 10, 5, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_nearest_sample_within_a_minute_is_used()
    {
        var far = Sample(-61);
        var near = Sample(-40);
        var nearest = Sample(20, live: true);

        Assert.Same(nearest, ListenerSample.Nearest([far, near, nearest], _at));
        Assert.Same(near, ListenerSample.Nearest([far, near], _at));
        Assert.Null(ListenerSample.Nearest([far], _at));
        Assert.Null(ListenerSample.Nearest([near], _at, liveOnly: true));
    }

    [Fact]
    public void The_archive_recorder_is_not_an_audience()
    {
        Assert.Equal(11, ListenerSample.Audience(12, Sample(0, recorder: true)));
        Assert.Equal(0, ListenerSample.Audience(0, Sample(0, recorder: true)));
        Assert.Equal(12, ListenerSample.Audience(12, Sample(0)));
        Assert.Equal(12, ListenerSample.Audience(12, null));
    }

    [Fact]
    public void A_csv_is_readable_by_a_french_spreadsheet_and_never_runs_a_formula()
    {
        var bytes = Csv.Write([["Spot", "=HYPERLINK(\"x\")"], ["a;b", "dit \"oui\""], ["+33", "été"]]);

        Assert.Equal(Encoding.UTF8.Preamble.ToArray(), bytes[..3]);
        Assert.Equal(
            "Spot;\"'=HYPERLINK(\"\"x\"\")\"\r\n\"a;b\";\"dit \"\"oui\"\"\"\r\n'+33;été\r\n",
            Encoding.UTF8.GetString(bytes[3..]));
    }

    private static ListenerSample Sample(int seconds, bool live = false, bool recorder = false) => new()
    {
        StationId = Guid.Empty,
        At = _at.AddSeconds(seconds),
        Listeners = 5,
        Live = live,
        Recorder = recorder,
    };
}
