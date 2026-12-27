using System.Globalization;
using System.Text;

namespace AzuraPortail.Core.Documents;

/// <summary>Colonne d'un tableau, largeur en points.</summary>
public readonly record struct PdfColumn(string Title, double Width);

/// <param name="Heading">Intertitre ; nul : le tableau suit directement l'en-tête.</param>
/// <param name="Empty">Écrit à la place d'un tableau sans ligne ; nul : les intitulés seuls.</param>
public sealed record PdfSection(
    string? Heading,
    IReadOnlyList<PdfColumn> Columns,
    IReadOnlyList<IReadOnlyList<string>> Rows,
    string? Empty = null);

/// <summary>
/// PDF A4 d'un titre, de quelques lignes et d'un tableau (ADR-49). Police Helvetica fournie par tout lecteur, donc
/// rien à embarquer : un caractère hors de l'alphabet latin devient « ? ».
/// </summary>
public static class PdfTable
{
    private const double PageWidth = 595;
    private const double PageHeight = 842;
    private const double Margin = 40;
    private const double Bottom = 70;
    private const double RowHeight = 14;
    private const double Size = 9;

    public static byte[] Render(
        string title,
        IReadOnlyList<string> header,
        IReadOnlyList<PdfColumn> columns,
        IReadOnlyList<IReadOnlyList<string>> rows,
        IReadOnlyList<string> notes) =>
        Render(title, header, [new PdfSection(null, columns, rows)], notes);

    public static byte[] Render(
        string title,
        IReadOnlyList<string> header,
        IReadOnlyList<PdfSection> sections,
        IReadOnlyList<string> notes)
    {
        var pages = new List<StringBuilder>();
        var page = new StringBuilder();
        var y = PageHeight - Margin - 14;
        Text(page, Margin, y, 14, bold: true, title, PageWidth - (2 * Margin));
        y -= 8;
        foreach (var line in header)
        {
            y -= RowHeight;
            Text(page, Margin, y, Size, bold: false, line, PageWidth - (2 * Margin));
        }

        foreach (var (heading, columns, rows, empty) in sections)
        {
            y -= 2 * RowHeight;

            // Un intertitre ne reste jamais seul en bas de page.
            if (y - (3 * RowHeight) < Bottom)
            {
                NewPage();
            }

            if (heading is not null)
            {
                Text(page, Margin, y, 11, bold: true, heading, PageWidth - (2 * Margin));
                y -= RowHeight + 2;
            }

            if (rows.Count == 0 && empty is not null)
            {
                Text(page, Margin, y, Size, bold: false, empty, PageWidth - (2 * Margin));
                continue;
            }

            Row(page, columns, y, [.. columns.Select(c => c.Title)], bold: true);
            foreach (var row in rows)
            {
                if (y - RowHeight < Bottom)
                {
                    NewPage();
                    Row(page, columns, y, [.. columns.Select(c => c.Title)], bold: true);
                }

                y -= RowHeight;
                Row(page, columns, y, row, bold: false);
            }
        }

        pages.Add(page);

        // Les mentions se répètent sur chaque page : une page isolée ne doit pas perdre leur sens.
        for (var i = 0; i < pages.Count; i++)
        {
            var at = Bottom - (2 * RowHeight);
            foreach (var note in notes)
            {
                Text(pages[i], Margin, at, 8, bold: false, note, PageWidth - (2 * Margin));
                at -= 11;
            }

            Text(pages[i], PageWidth - Margin - 30, 20, 8, bold: false, $"{i + 1} / {pages.Count}", 30);
        }

        return Assemble(pages);

        void NewPage()
        {
            pages.Add(page);
            page = new StringBuilder();
            y = PageHeight - Margin - RowHeight;
        }
    }

    private static void Row(
        StringBuilder page, IReadOnlyList<PdfColumn> columns, double y, IReadOnlyList<string> cells, bool bold)
    {
        var x = Margin;
        for (var i = 0; i < columns.Count; i++)
        {
            Text(page, x, y, Size, bold, cells[i], columns[i].Width - 4);
            x += columns[i].Width;
        }
    }

    /// <summary>Le texte est coupé à sa largeur : il ne recouvre jamais la colonne voisine.</summary>
    private static void Text(
        StringBuilder page, double x, double y, double size, bool bold, string text, double width) =>
        page.Append(CultureInfo.InvariantCulture, $"q {x} {y - 3} {width} {size + 4} re W n BT /F{(bold ? 2 : 1)} ")
            .Append(CultureInfo.InvariantCulture, $"{size} Tf {x} {y} Td (")
            .Append(Escape(text))
            .Append(") Tj ET Q\n");

    /// <summary>Encodage WinAnsi, chaque octet écrit comme un caractère Latin-1.</summary>
    private static string Escape(string text)
    {
        var escaped = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            var code = character switch
            {
                '€' => '\u0080',
                '‚' => '\u0082',
                '…' => '\u0085',
                'Œ' => '\u008C',
                '‘' => '\u0091',
                '’' => '\u0092',
                '“' => '\u0093',
                '”' => '\u0094',
                '–' => '\u0096',
                '—' => '\u0097',
                'œ' => '\u009C',
                'Ÿ' => '\u009F',
                < ' ' or (>= '\u007F' and < '\u00A0') => ' ',
                > '\u00FF' => '?',
                _ => character,
            };
            if (code is '(' or ')' or '\\')
            {
                escaped.Append('\\');
            }

            escaped.Append(code);
        }

        return escaped.ToString();
    }

    /// <summary>Objets 1 à 4 : catalogue, pages, deux polices. Puis une page et son contenu à la suite.</summary>
    private static byte[] Assemble(List<StringBuilder> pages)
    {
        const string Font = "<< /Type /Font /Subtype /Type1 /Encoding /WinAnsiEncoding /BaseFont /";
        var kids = string.Join(' ', Enumerable.Range(0, pages.Count).Select(i => $"{5 + (2 * i)} 0 R"));
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Count {pages.Count} /Kids [{kids}] >>",
            Font + "Helvetica >>",
            Font + "Helvetica-Bold >>",
        };
        foreach (var page in pages)
        {
            objects.Add("<< /Type /Page /Parent 2 0 R "
                + string.Create(CultureInfo.InvariantCulture, $"/MediaBox [0 0 {PageWidth} {PageHeight}] ")
                + $"/Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {objects.Count + 2} 0 R >>");
            objects.Add($"<< /Length {page.Length} >>\nstream\n{page}\nendstream");
        }

        // Un caractère vaut un octet : les positions se comptent sur le texte.
        var file = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(file.Length);
            file.Append(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        var table = file.Length;
        file.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            file.Append(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n");
        }

        file.Append(CultureInfo.InvariantCulture,
            $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{table}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(file.ToString());
    }
}
