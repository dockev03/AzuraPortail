using System.Globalization;
using System.Text;
using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Documents;
using AzuraPortail.Infrastructure.Texts;

namespace AzuraPortail.Infrastructure.Ads;

/// <summary>
/// Export CSV des campagnes closes (PUB-10) : une ligne par passage, ajustements compris. Un passage n'y figure
/// qu'une fois, avec son état. Aucun prix (ADR-7).
/// </summary>
public static class ClosureDocument
{
    public static byte[] ToCsv(IEnumerable<Closure> closures)
    {
        var csv = new StringBuilder();
        csv.Append(Csv.Line(
            Text("closure.id"), Text("closure.closed_at"), Text("proof.advertiser"), Text("closure.advertiser_ref"),
            Text("proof.campaign"), Text("closure.campaign_ref"), Text("proof.date"), Text("proof.time"),
            Text("proof.offset"), Text("proof.spot"), Text("proof.mode"), Text("proof.listeners"),
            Text("closure.status"), Text("closure.reason")));
        foreach (var closure in closures)
        {
            Append(csv, closure);
        }

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(csv.ToString())];
    }

    private static void Append(StringBuilder csv, Closure closure)
    {
        var lines = closure.Content.Airings.ToDictionary(a => a.Id, a => (Airing: a, Status: "retained", Reason: ""));
        foreach (var adjustment in closure.Adjustments)
        {
            lines[adjustment.Airing.Id] = adjustment.Kind == AdjustmentKind.Withdrawal
                ? (adjustment.Airing, "withdrawn", adjustment.Reason ?? "")
                : (adjustment.Airing, "late_proof", "");
        }

        foreach (var (airing, status, reason) in lines.Values.OrderBy(l => l.Airing.At).ThenBy(l => l.Airing.Id))
        {
            csv.Append(Csv.Line(
                closure.Id.ToString(),
                closure.ClosedAt.ToString("yyyy-MM-dd HH:mm:ss 'UTC'zzz", CultureInfo.InvariantCulture),
                closure.Content.Advertiser.Name,
                closure.Content.Advertiser.ExternalRef,
                closure.Content.Campaign.Name,
                closure.Content.Campaign.ExternalRef,
                airing.At?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? Text("proof.unknown"),
                airing.At?.ToString("HH:mm:ss", CultureInfo.InvariantCulture) ?? Text("proof.unknown"),
                // Sans préfixe, « +02:00 » serait pris pour une formule.
                airing.At?.ToString("'UTC'zzz", CultureInfo.InvariantCulture) ?? Text("proof.unknown"),
                airing.Spot,
                airing.Mode switch
                {
                    "live" => Text("proof.live"),
                    "h24" => Text("proof.h24"),
                    _ => Text("proof.unknown"),
                },
                airing.Listeners?.ToString(CultureInfo.InvariantCulture) ?? Text("proof.unknown"),
                Text("closure.status." + status),
                reason));
        }
    }

    private static string Text(string key) => ServerTexts.Get(key);
}
