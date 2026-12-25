using System.Text;

namespace AzuraPortail.Core.Ads;

/// <summary>
/// Un passage prouvé (PUB-09). Les instants sont à l'heure de la station, décalage compris.
/// </summary>
/// <param name="Origin">Voir <see cref="Plays.PlayOrigin"/> : H24, ou studio pendant un direct.</param>
/// <param name="Listeners">Connectés au moment du passage, pas une audience mesurée. Nul : non disponible.</param>
/// <param name="HasExtract">L'archive contient encore ce passage.</param>
public sealed record AdReportLine(
    Guid PlacementId,
    DateTimeOffset Start,
    DateTimeOffset End,
    string Spot,
    int? Version,
    int PlayedMs,
    string Origin,
    int? Listeners,
    bool HasExtract);

/// <summary>Justificatif d'une campagne.</summary>
/// <param name="Missed">Passages non diffusés ou trop courts, rattrapés compris.</param>
/// <param name="MadeGood">Parmi les manqués, ceux qu'un autre passage a remplacés.</param>
public sealed record AdReport(
    Guid CampaignId,
    string Advertiser,
    string Campaign,
    DateOnly StartDate,
    DateOnly EndDate,
    int Planned,
    int Missed,
    int MadeGood,
    IReadOnlyList<AdReportLine> Lines)
{
    public int Aired => Lines.Count;
}

/// <summary>CSV lisible par un tableur français : point-virgule et marque UTF-8.</summary>
public static class Csv
{
    private const string Formulas = "=+-@\t\r";

    public static byte[] Write(IEnumerable<IReadOnlyList<string>> rows)
    {
        var text = new StringBuilder();
        foreach (var row in rows)
        {
            text.AppendJoin(';', row.Select(Cell)).Append("\r\n");
        }

        return [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(text.ToString())];
    }

    /// <summary>Un texte saisi ne doit jamais être lu comme une formule par le tableur.</summary>
    private static string Cell(string value)
    {
        var safe = value.Length > 0 && Formulas.Contains(value[0], StringComparison.Ordinal) ? "'" + value : value;
        return safe.AsSpan().IndexOfAny(";\"\r\n") < 0
            ? safe
            : $"\"{safe.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }
}
