using System.Globalization;
using System.Text;

namespace AzuraPortail.Core.Music;

public static class MusicRules
{
    /// <summary>Code ISO 639 « sans contenu linguistique » : ni inconnue, ni francophone.</summary>
    public const string Instrumental = "zxx";

    public const int MaxTextLength = 255;
    public const int MaxAlbumLength = 200;
    public const int MaxCreditLength = 200;
    public const int MaxTags = 20;
    public const int MaxTagLength = 40;
    public const int MinBpm = 30;
    public const int MaxBpm = 300;
    public const int MinEnergy = 1;
    public const int MaxEnergy = 5;

    private static readonly Dictionary<string, string> _languages = new(StringComparer.Ordinal)
    {
        ["fra"] = "fr",
        ["fre"] = "fr",
        ["french"] = "fr",
        ["francais"] = "fr",
        ["eng"] = "en",
        ["english"] = "en",
        ["anglais"] = "en",
        ["spa"] = "es",
        ["spanish"] = "es",
        ["espagnol"] = "es",
        ["deu"] = "de",
        ["ger"] = "de",
        ["german"] = "de",
        ["allemand"] = "de",
        ["ita"] = "it",
        ["italian"] = "it",
        ["italien"] = "it",
        ["por"] = "pt",
        ["portuguese"] = "pt",
        ["portugais"] = "pt",
        ["ara"] = "ar",
        ["arabic"] = "ar",
        ["arabe"] = "ar",
        [Instrumental] = Instrumental,
        ["instrumental"] = Instrumental,
    };

    /// <summary>
    /// Code à deux lettres (ou « zxx ») d'après une balise ou une saisie. Nul si vide ou non reconnu : mieux
    /// vaut « inconnue » qu'une langue supposée.
    /// </summary>
    public static string? NormalizeLanguage(string? value)
    {
        var folded = Fold(value);
        if (_languages.TryGetValue(folded, out var code))
        {
            return code;
        }

        return folded.Length == 2 && folded.All(char.IsAsciiLetter) ? folded : null;
    }

    /// <summary>12 caractères sans tirets ni espaces, en majuscules. Nul si ce n'est pas un ISRC.</summary>
    public static string? NormalizeIsrc(string? value)
    {
        var compact = string.Concat((value ?? string.Empty).Where(c => c != '-' && !char.IsWhiteSpace(c)))
            .ToUpperInvariant();
        return compact.Length == 12 && compact.All(char.IsAsciiLetterOrDigit) ? compact : null;
    }

    /// <summary>Minuscules, sans accents, lettres et chiffres seulement, mots séparés par une espace.</summary>
    public static string Words(string? value)
    {
        var result = new StringBuilder();
        var separate = false;
        foreach (var c in (value ?? string.Empty).Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (!char.IsLetterOrDigit(c))
            {
                separate = result.Length > 0;
                continue;
            }

            if (separate)
            {
                result.Append(' ');
                separate = false;
            }

            result.Append(char.ToLowerInvariant(c));
        }

        return result.ToString();
    }

    /// <summary>Comme <see cref="Words"/>, sans les espaces : « AC/DC » et « ACDC » se rejoignent.</summary>
    public static string Fold(string? value) => Words(value).Replace(" ", string.Empty, StringComparison.Ordinal);

    /// <summary>Étiquettes nettoyées, sans doublon de casse ni d'accents, triées.</summary>
    public static List<string> CleanTags(IEnumerable<string> tags) =>
    [
        .. tags.Select(tag => tag.Trim())
            .Where(tag => tag.Length > 0)
            .DistinctBy(tag => Words(tag))
            .Order(StringComparer.CurrentCultureIgnoreCase),
    ];
}
