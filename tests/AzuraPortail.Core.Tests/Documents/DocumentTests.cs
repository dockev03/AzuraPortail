using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AzuraPortail.Core.Documents;
using Xunit;

namespace AzuraPortail.Core.Tests.Documents;

public sealed class DocumentTests
{
    [Fact]
    public void A_cell_never_becomes_a_formula() =>
        Assert.Equal("\"'=1+1\";\"a \"\"b\"\"\";\"\"\r\n", Csv.Line("=1+1", "a \"b\"", null));

    [Fact]
    public void A_pdf_points_to_its_objects_and_keeps_french_text()
    {
        var rows = Enumerable.Range(0, 120)
            .Select(i => (IReadOnlyList<string>)[$"Ligne {i}", "Été (œuf) \\ 5 € 日"])
            .ToList();

        var bytes = PdfTable.Render("Titre", ["Station"], [new("A", 100), new("B", 200)], rows, ["Mention"]);
        var text = Encoding.Latin1.GetString(bytes);

        Assert.StartsWith("%PDF-1.4", text, StringComparison.Ordinal);
        Assert.Contains("(Été \\(\u009Cuf\\) \\\\ 5 \u0080 ?)", text, StringComparison.Ordinal);
        Assert.Contains("/Count 3 ", text, StringComparison.Ordinal);
        Assert.Equal(3, Regex.Count(text, "\\(Mention\\)"));

        // Chaque position de la table désigne bien le début de son objet.
        var table = int.Parse(
            Regex.Match(text, "startxref\n(\\d+)").Groups[1].Value, CultureInfo.InvariantCulture);
        Assert.Equal("xref", text.Substring(table, 4));
        var offsets = Regex.Matches(text[table..], "(\\d{10}) 00000 n");
        for (var i = 0; i < offsets.Count; i++)
        {
            var offset = int.Parse(offsets[i].Groups[1].Value, CultureInfo.InvariantCulture);
            Assert.StartsWith($"{i + 1} 0 obj", text[offset..], StringComparison.Ordinal);
        }
    }
}
