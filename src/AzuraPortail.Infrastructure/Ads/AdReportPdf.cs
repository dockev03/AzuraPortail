using System.Globalization;
using AzuraPortail.Core;
using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Theming;
using AzuraPortail.Infrastructure.Branding;
using AzuraPortail.Infrastructure.Texts;
using SkiaSharp;

namespace AzuraPortail.Infrastructure.Ads;

/// <summary>
/// Justificatif en PDF (PUB-09), A4. La police est embarquée : l'image du serveur n'en fournit aucune.
/// </summary>
public static class AdReportPdf
{
    private const float Width = 595;
    private const float Height = 842;
    private const float Margin = 36;
    private const float Row = 15;
    private const float Bottom = Height - 70;

    private static readonly SKTypeface _regular = Load("DejaVuSans.ttf");
    private static readonly SKTypeface _bold = Load("DejaVuSans-Bold.ttf");

    /// <summary>Largeurs des colonnes, dans l'ordre de <see cref="AdReportReader.Headers"/>.</summary>
    private static readonly float[] _columns = [54, 42, 56, 120, 40, 50, 48, 113];

    public static byte[] Render(AdReport report, Station station, byte[]? logo, DateTimeOffset generatedAt)
    {
        var accent = SKColor.Parse(
            ThemePalette.From(StationSettingsService.ThemeOf(station)).Light["--color-primary-strong"]);
        using var stream = new MemoryStream();
        using (var document = SKDocument.CreatePdf(stream))
        using (var pen = new Pen(accent))
        using (var image = logo is null ? null : SKImage.FromEncodedData(logo))
        {
            var pages = Paginate(report.Lines);
            for (var page = 0; page < pages.Count; page++)
            {
                var canvas = document.BeginPage(Width, Height);
                var y = page == 0 ? Summary(canvas, pen, report, station, image) : Margin + 10;
                y = TableHead(canvas, pen, y);
                foreach (var line in pages[page])
                {
                    Cells(canvas, pen, AdReportReader.Cells(line), y, bold: false);
                    y += Row;
                }

                if (report.Lines.Count == 0)
                {
                    pen.Text(canvas, ServerTexts.Get("report.empty"), Margin, y, 9);
                }

                Footer(canvas, pen, generatedAt, page + 1, pages.Count);
                document.EndPage();
            }

            document.Close();
        }

        return stream.ToArray();
    }

    /// <summary>La première page porte l'en-tête : elle tient moins de lignes.</summary>
    private static List<AdReportLine[]> Paginate(IReadOnlyList<AdReportLine> lines)
    {
        const int First = 34;
        const int Next = 46;
        return lines.Count <= First
            ? [[.. lines]]
            : [[.. lines.Take(First)], .. lines.Skip(First).Chunk(Next)];
    }

    private static float Summary(SKCanvas canvas, Pen pen, AdReport report, Station station, SKImage? logo)
    {
        var x = Margin;
        if (logo is not null)
        {
            var scale = Math.Min(120f / logo.Width, 40f / logo.Height);
            canvas.DrawImage(
                logo, new SKRect(x, Margin, x + (logo.Width * scale), Margin + (logo.Height * scale)),
                new SKSamplingOptions(SKCubicResampler.Mitchell));
            x += (logo.Width * scale) + 12;
        }

        pen.Text(canvas, station.Name, x, Margin + 17, 16, bold: true, maxWidth: Width - Margin - x);
        if (station.Slogan is { } slogan)
        {
            pen.Text(canvas, slogan, x, Margin + 33, 9, maxWidth: Width - Margin - x);
        }

        var y = Margin + 70;
        pen.Text(canvas, ServerTexts.Get("report.title"), Margin, y, 14, bold: true, accent: true);
        y += 22;
        var period = ServerTexts.Get("report.period_value", new Dictionary<string, string>
        {
            ["from"] = Day(report.StartDate),
            ["to"] = Day(report.EndDate),
        });
        var missed = report.Missed.ToString(CultureInfo.InvariantCulture);
        if (report.MadeGood > 0)
        {
            missed += $" ({ServerTexts.Get("report.made_good")} : {report.MadeGood.ToString(CultureInfo.InvariantCulture)})";
        }

        foreach (var (key, value) in new[]
        {
            ("advertiser", report.Advertiser),
            ("campaign", report.Campaign),
            ("period", period),
            ("planned", report.Planned.ToString(CultureInfo.InvariantCulture)),
            ("aired", report.Aired.ToString(CultureInfo.InvariantCulture)),
            ("missed", missed),
        })
        {
            pen.Text(canvas, ServerTexts.Get($"report.{key}"), Margin, y, 9, bold: true);
            pen.Text(canvas, value, Margin + 120, y, 9, maxWidth: Width - (2 * Margin) - 120);
            y += 14;
        }

        return y + 16;
    }

    private static float TableHead(SKCanvas canvas, Pen pen, float y)
    {
        // Le dernier titre est long : sur deux lignes, à la largeur de sa colonne.
        var headers = AdReportReader.Headers();
        Cells(canvas, pen, [.. headers.Take(headers.Count - 1), ""], y, bold: true);
        var x = Margin + _columns.Take(_columns.Length - 1).Sum();
        var words = headers[^1].Split(' ');
        pen.Text(canvas, string.Join(' ', words.Take(2)), x, y - 9, 7.5f, bold: true);
        pen.Text(canvas, string.Join(' ', words.Skip(2)), x, y, 7.5f, bold: true);
        pen.Rule(canvas, y + 4);
        return y + Row + 2;
    }

    private static void Cells(SKCanvas canvas, Pen pen, IReadOnlyList<string> cells, float y, bool bold)
    {
        var x = Margin;
        for (var i = 0; i < cells.Count; i++)
        {
            pen.Text(canvas, cells[i], x, y, 7.5f, bold, maxWidth: _columns[i] - 4);
            x += _columns[i];
        }
    }

    private static void Footer(SKCanvas canvas, Pen pen, DateTimeOffset at, int page, int pages)
    {
        pen.Rule(canvas, Height - 54);
        pen.Text(canvas, ServerTexts.Get("report.note"), Margin, Height - 42, 7, maxWidth: Width - (2 * Margin));
        pen.Text(canvas, ServerTexts.Get("report.generated", new Dictionary<string, string>
        {
            ["at"] = at.ToString("dd'/'MM'/'yyyy HH':'mm", CultureInfo.InvariantCulture),
        }), Margin, Height - 30, 7);
        pen.Text(canvas, ServerTexts.Get("report.page", new Dictionary<string, string>
        {
            ["page"] = page.ToString(CultureInfo.InvariantCulture),
            ["pages"] = pages.ToString(CultureInfo.InvariantCulture),
        }), Width - Margin - 60, Height - 30, 7);
    }

    private static string Day(DateOnly date) => date.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture);

    private static SKTypeface Load(string name)
    {
        using var stream = typeof(AdReportPdf).Assembly.GetManifestResourceStream($"AzuraPortail.Fonts.{name}")!;
        using var data = SKData.Create(stream);
        return SKTypeface.FromData(data);
    }

    private sealed class Pen(SKColor accentColor) : IDisposable
    {
        private readonly SKPaint _text = new() { Color = SKColor.Parse("#252027"), IsAntialias = true };
        private readonly SKPaint _accent = new() { Color = accentColor, IsAntialias = true };

        public void Text(
            SKCanvas canvas, string value, float x, float y, float size,
            bool bold = false, bool accent = false, float? maxWidth = null)
        {
            using var font = new SKFont(bold ? _bold : _regular, size);
            if (maxWidth is { } width && font.MeasureText(value) > width)
            {
                var length = value.Length;
                while (length > 0 && font.MeasureText(value[..length] + "…") > width)
                {
                    length--;
                }

                value = value[..length] + "…";
            }

            canvas.DrawText(value, x, y, SKTextAlign.Left, font, accent ? _accent : _text);
        }

        public void Rule(SKCanvas canvas, float y) => canvas.DrawRect(Margin, y, Width - (2 * Margin), 0.8f, _accent);

        public void Dispose()
        {
            _text.Dispose();
            _accent.Dispose();
        }
    }
}
