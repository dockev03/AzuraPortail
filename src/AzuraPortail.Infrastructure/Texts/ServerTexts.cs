using System.Collections.Frozen;
using System.Text.Json;

namespace AzuraPortail.Infrastructure.Texts;

/// <summary>Textes produits par le serveur : journal, e-mails, notifications. Français seul en V1.</summary>
public static class ServerTexts
{
    private static readonly FrozenDictionary<string, string> _texts = Load();

    /// <summary>Remplace chaque « {nom} » par sa valeur. Une clé inconnue est une erreur de code.</summary>
    public static string Get(string key, IReadOnlyDictionary<string, string>? values = null)
    {
        var text = _texts[key];
        foreach (var (name, value) in values ?? FrozenDictionary<string, string>.Empty)
        {
            text = text.Replace("{" + name + "}", value, StringComparison.Ordinal);
        }

        return text;
    }

    /// <summary>Nul si la clé est inconnue : pour ce qui vient de la base, qu'un oubli ne doit pas rendre illisible.</summary>
    public static string? Find(string key) => _texts.GetValueOrDefault(key);

    private static FrozenDictionary<string, string> Load()
    {
        using var stream = typeof(ServerTexts).Assembly.GetManifestResourceStream("AzuraPortail.Texts.fr.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!.ToFrozenDictionary(StringComparer.Ordinal);
    }
}
