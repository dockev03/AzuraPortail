using System.Globalization;
using AzuraPortail.Core.Documents;
using AzuraPortail.Core.Statistics;
using AzuraPortail.Infrastructure.Texts;

namespace AzuraPortail.Infrastructure.Reports;

/// <summary>Rapport d'émission en PDF, à l'heure de la station.</summary>
public static class ShowReportDocument
{
    public static string FileName(ShowReportData report) => string.Create(
        CultureInfo.InvariantCulture,
        $"rapport-{report.Block.Date:yyyy-MM-dd}-{report.Clock.ToLocal(report.Block.Start):HHmm}.pdf");

    public static string Title(ShowReportData report) => Text("title", new()
    {
        ["show"] = report.Show,
        ["date"] = report.Block.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
    });

    public static byte[] ToPdf(ShowReportData report)
    {
        var header = new List<string>
        {
            string.IsNullOrEmpty(report.Slogan) ? report.Station : $"{report.Station} · {report.Slogan}",
            Text("planned", new() { ["start"] = Time(report.Block.Start), ["end"] = Time(report.Block.End) }),
        };
        header.AddRange(report.Lives.Select(live => Text("lived", new()
        {
            ["start"] = Time(live.Start),
            ["end"] = live.End is { } end ? Time(end) : Text("ongoing"),
        })));
        header.Add(Listeners(report));
        if (report.Talk is { } talk)
        {
            header.Add(Text("talk", new()
            {
                ["time"] = talk.Tracked > TimeSpan.Zero ? Length(talk.Open) : Text("unavailable"),
            }));
        }

        return PdfTable.Render(
            Title(report),
            header,
            [
                new(
                    Text("missing"),
                    [new(Text("detail"), 515)],
                    [.. report.Missing.Select(m => (IReadOnlyList<string>)[Missing(report, m)])],
                    Text("nothing_missing")),
                new(
                    Text("titles"),
                    [
                        new(Text("time"), 60), new(Text("duration"), 55), new(Text("title_column"), 220),
                        new(Text("artist"), 120), new(Text("kind"), 60),
                    ],
                    [.. report.Lines.Select(l => (IReadOnlyList<string>)
                    [
                        Time(l.At), l.Duration is { } length ? Length(length) : string.Empty, l.Title, l.Artist, Text("kind_" + l.Kind),
                    ])],
                    Text("no_title")),
                new(
                    Text("incidents"),
                    [new(Text("time"), 60), new(Text("end"), 60), new(Text("detail"), 395)],
                    [.. report.Incidents.Select(i => (IReadOnlyList<string>)
                    [
                        Time(i.At), i.Until is { } until ? Time(until) : string.Empty, Incident(i),
                    ])],
                    Text("no_incident")),
                new(
                    Text("markers"),
                    [new(Text("time"), 60), new(Text("detail"), 455)],
                    [.. report.Markers.Select(m => (IReadOnlyList<string>)[Time(m.At), m.Label ?? string.Empty])],
                    Text("no_marker")),
            ],
            [Text("note_proof"), Text("note_listeners")]);

        string Time(DateTimeOffset instant) =>
            report.Clock.ToLocal(instant).ToString("HH:mm:ss", CultureInfo.InvariantCulture);
    }

    /// <summary>Valeurs réelles, même pour une petite audience ; sans relevé, « non disponible ».</summary>
    private static string Listeners(ShowReportData report)
    {
        if (report.Audience.Average is not { } average)
        {
            return Text("listeners_none");
        }

        var line = Text("listeners", new()
        {
            ["average"] = Number(average),
            ["maximum"] = report.Audience.Maximum!.Value.ToString(CultureInfo.InvariantCulture),
        });
        return report.Reference is { Average: { } usual, Weeks: var weeks }
            ? line + " " + Text("reference", new()
            {
                ["average"] = Number(usual),
                ["weeks"] = weeks.ToString(CultureInfo.InvariantCulture),
            })
            : line;
    }

    private static string Missing(ShowReportData report, ReportMissing missing) =>
        Text("missing_" + missing.Kind, new()
        {
            ["since"] = missing.Since is { } since
                ? report.Clock.ToLocal(since).ToString("dd/MM HH:mm", CultureInfo.InvariantCulture)
                : Text("never"),
            ["time"] = Length(missing.Tracked ?? TimeSpan.Zero),
        });

    private static string Incident(ReportIncident incident) => Text(
        incident.Kind == ReportIncidentKind.Archive ? "archive_" + incident.Detail : "incident_" + incident.Kind,
        new() { ["label"] = incident.Detail });

    private static string Length(TimeSpan duration) => AirLogRules.Length(duration, AirLogDurationFormat.Clock);

    private static string Number(double value) => value.ToString("0.#", CultureInfo.InvariantCulture).Replace('.', ',');

    private static string Text(string key, Dictionary<string, string>? values = null) =>
        ServerTexts.Get("report." + key, values);
}
