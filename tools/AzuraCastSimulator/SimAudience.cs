using AzuraPortail.Infrastructure.AzuraCast;

namespace AzuraCastSimulator;

/// <summary>
/// Audience simulée : quelques auditeurs fidèles, à l'écoute dix minutes par heure demandée. De quoi remplir les
/// écrans, sans prétendre ressembler à une vraie station.
/// </summary>
public sealed class SimAudience
{
    private static readonly (string Country, string Region, string City, string Device, string Os, string Client)[] _people =
    [
        ("FR", "Normandy", "Caen", "mobile", "Android", "Chrome Mobile"),
        ("FR", "Île-de-France", "Paris", "desktop", "Windows", "Firefox"),
        ("BE", "Wallonia", "Namur", "player", "", "VLC"),
        ("", "", "", "player", "", ""),
    ];

    public PluginAudienceSettings Settings { get; set; } = new(PluginAudienceSettings.All, 60);

    public PluginAudience Measure(IReadOnlyList<AudienceWindow> windows, DateTimeOffset now)
    {
        if (Settings.Level != PluginAudienceSettings.All)
        {
            throw new SimException(409, "audience_disabled", "Le réglage « analytics » doit être « all ».");
        }

        if (windows is null or [] || windows.Any(w => w.To <= w.From)
            || windows.Zip(windows.Skip(1)).Any(pair => pair.Second.From < pair.First.To))
        {
            throw new SimException(400, "invalid_windows", "Périodes triées et sans chevauchement attendues.");
        }

        var since = now.AddDays(-(Settings.KeepDays == 0 ? 60 : Settings.KeepDays));
        var seconds = (long)windows.Where(w => w.To > since).Sum(w => (w.To - w.From).TotalSeconds) / 6;
        var plays = (int)(seconds / 600) + 1;
        return seconds == 0
            ? new(Settings.KeepDays, since, new(0, 0, 0), new(0, 0, 0), [])
            : new(
                Settings.KeepDays,
                since,
                new(_people.Length, _people.Length * plays, _people.Length * seconds),
                new(1, 1, 5),
                [
                    .. Lines("country", p => (null, null, p.Country)),
                    .. Lines("region", p => (p.Country, null, p.Region)),
                    .. Lines("city", p => (p.Country, p.Region, p.City)),
                    .. Lines("device", p => (null, null, p.Device)),
                    .. Lines("os", p => (null, null, p.Os)),
                    .. Lines("client", p => (null, null, p.Client)),
                    new("bot", null, null, "Googlebot (Search bot)", 1, 1, 5),
                ]);

        IEnumerable<PluginAudienceLine> Lines(
            string dimension,
            Func<(string Country, string Region, string City, string Device, string Os, string Client),
                (string? Country, string? Region, string Value)> trait) =>
            _people.GroupBy(trait).Select(g => new PluginAudienceLine(
                dimension, g.Key.Country, g.Key.Region, g.Key.Value, g.Count(), g.Count() * plays, g.Count() * seconds));
    }
}
