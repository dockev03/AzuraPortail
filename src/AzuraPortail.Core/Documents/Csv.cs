namespace AzuraPortail.Core.Documents;

/// <summary>Lignes CSV pour un tableur réglé en français : point-virgule, et un BOM écrit par l'appelant.</summary>
public static class Csv
{
    public static string Line(params string?[] cells) => Line(';', cells);

    public static string Line(char separator, IEnumerable<string?> cells) =>
        string.Join(separator, cells.Select(Cell)) + "\r\n";

    private static string Cell(string? value)
    {
        value ??= string.Empty;

        // Un tableur exécute une cellule qui commence ainsi : l'apostrophe l'en empêche.
        // Un nombre négatif n'est pas une formule : il doit rester un nombre.
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r' or '\n' && !IsNegative(value))
        {
            value = "'" + value;
        }

        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    private static bool IsNegative(string value) =>
        value.Length > 1 && value[0] == '-' && char.IsAsciiDigit(value[1]) && char.IsAsciiDigit(value[^1])
        && value.Skip(1).All(c => char.IsAsciiDigit(c) || c == ',');
}
