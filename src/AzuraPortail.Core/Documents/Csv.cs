namespace AzuraPortail.Core.Documents;

/// <summary>Lignes CSV pour un tableur réglé en français : point-virgule, et un BOM écrit par l'appelant.</summary>
public static class Csv
{
    public static string Line(params string?[] cells) => string.Join(';', cells.Select(Cell)) + "\r\n";

    private static string Cell(string? value)
    {
        value ??= string.Empty;

        // Un tableur exécute une cellule qui commence ainsi : l'apostrophe l'en empêche.
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r' or '\n')
        {
            value = "'" + value;
        }

        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }
}
