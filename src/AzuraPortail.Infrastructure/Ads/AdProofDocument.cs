using System.Globalization;
using System.Text;
using AzuraPortail.Core.Documents;
using AzuraPortail.Infrastructure.Texts;

namespace AzuraPortail.Infrastructure.Ads;

/// <summary>Justificatif en CSV et en PDF, à l'heure de la station.</summary>
public static class AdProofDocument
{
    public static byte[] ToCsv(Proof proof)
    {
        var csv = new StringBuilder();
        csv.Append(Csv.Line(
            Text("date"), Text("time"), Text("offset"), Text("spot"), Text("mode"), Text("listeners")));
        foreach (var airing in proof.Airings)
        {
            var at = airing.At is { } instant ? proof.Clock.ToLocal(instant) : (DateTimeOffset?)null;
            csv.Append(Csv.Line(
                at?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? Text("unknown"),
                at?.ToString("HH:mm:ss", CultureInfo.InvariantCulture) ?? Text("unknown"),
                // Sans préfixe, « +02:00 » serait pris pour une formule.
                at?.ToString("'UTC'zzz", CultureInfo.InvariantCulture) ?? Text("unknown"),
                airing.Spot,
                Mode(airing),
                Listeners(airing)));
        }

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(csv.ToString())];
    }

    public static byte[] ToPdf(Proof proof)
    {
        var campaign = proof.Campaign;
        var header = new List<string>
        {
            string.IsNullOrEmpty(proof.Slogan) ? proof.Station : $"{proof.Station} · {proof.Slogan}",
            $"{Text("advertiser")} : {proof.Advertiser}",
            $"{Text("campaign")} : {campaign.Name}",
            $"{Text("period")} : {Date(campaign.StartDate)} - {Date(campaign.EndDate)}",
            $"{Text("counts")} : {campaign.PlannedAirings} / {proof.Airings.Count} / {proof.Missed}"
                + $" / {proof.MadeGood}",
            $"{Text("issued")} : "
                + proof.Clock.ToLocal(proof.Clock.UtcNow).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture),
        };
        if (!string.IsNullOrEmpty(campaign.ExternalRef))
        {
            header.Insert(3, $"{Text("reference")} : {campaign.ExternalRef}");
        }

        if (proof.ClosureId is { } closure)
        {
            header.Add($"{Text("closure")} : {closure}");
        }

        if (!proof.IsFinal)
        {
            header.Add(Text("provisional"));
        }

        var rows = proof.Airings.Select(airing =>
        {
            var at = airing.At is { } instant ? proof.Clock.ToLocal(instant) : (DateTimeOffset?)null;
            return (IReadOnlyList<string>)
            [
                at?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? Text("unknown"),
                // Le décalage lève le doute de l'heure répétée à l'automne.
                at?.ToString("HH:mm:ss '('zzz')'", CultureInfo.InvariantCulture) ?? Text("unknown"),
                airing.Spot,
                Mode(airing),
                Listeners(airing),
            ];
        }).ToList();

        return PdfTable.Render(
            Text("title"),
            header,
            [
                new(Text("date"), 65),
                new(Text("time"), 90),
                new(Text("spot"), 225),
                new(Text("mode"), 55),
                new(Text("listeners_short"), 80),
            ],
            rows,
            [Text("note_proof"), Text("note_listeners")]);
    }

    private static string Mode(ProofAiring airing) => airing.IsLive switch
    {
        true => Text("live"),
        false => Text("h24"),
        null => Text("unknown"),
    };

    private static string Listeners(ProofAiring airing) =>
        airing.Listeners?.ToString(CultureInfo.InvariantCulture) ?? Text("unknown");

    private static string Date(DateOnly date) => date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    private static string Text(string key) => ServerTexts.Get("proof." + key);
}
