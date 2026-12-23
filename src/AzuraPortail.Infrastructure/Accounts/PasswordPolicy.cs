using System.Text;

namespace AzuraPortail.Infrastructure.Accounts;

/// <summary>12 caractères au moins, et rien de courant ou de devinable.</summary>
public static class PasswordPolicy
{
    public const int MinLength = 12;

    public const int MaxLength = 200;

    private const int MinDistinctCharacters = 5;

    // Mots de base des listes publiques de mots de passe divulgués, en français et en anglais.
    // « M0tDeP@sse2026! » se ramène à « motdepasse » avant la comparaison.
    private static readonly HashSet<string> _commonWords = new(StringComparer.Ordinal)
    {
        "abcdef", "abcdefgh", "abcdefghijkl", "abcdefghijklmnopqrstuvwxyz", "admin", "administrateur",
        "administrator", "amour", "animateur", "antenne", "azerty", "azertyuiop", "azertyuiopqsdfghjklm",
        "azertyqwerty", "azuracast", "azuraportail", "baseball", "basketball", "bienvenue", "bonjour",
        "bonjourbonjour", "camille", "changeme", "changemenow", "changezmoi", "chocolat", "chouchou",
        "computer", "connexion", "coucou", "default", "doudou", "dragon", "football", "france",
        "guitare", "iloveyou", "iloveyouforever", "jetaime", "jetaimemonamour", "jetaimepourlavie",
        "letmein", "letmeinplease", "liverpool", "login", "loulou", "marseille", "master", "michael",
        "micheljackson", "michaeljackson", "monamour", "monkey", "motdepasse", "motdepassemotdepasse",
        "musique", "nicolas", "ordinateur", "parisparis", "parissaintgermain", "passe", "passer",
        "passphrase", "password", "passwordpassword", "pokemon", "portail", "princess", "princesse",
        "qsdfghjklm", "qwerty", "qwertyuiop", "qwertyuiopasdfghjklzxcvbnm", "qwertyuiopasdf", "radio",
        "radioradio", "secret", "soleil", "starwars", "sunshine", "superman", "supersecret", "test",
        "testtest", "thisisapassword", "trustnoone", "unknown", "welcome", "welcometo", "wxcvbn",
    };

    public static bool IsAcceptable(string password, string email)
    {
        if (password.Length is < MinLength or > MaxLength
            || password.EnumerateRunes().Distinct().Count() < MinDistinctCharacters
            || password.All(char.IsAsciiDigit))
        {
            return false;
        }

        var lower = password.ToLowerInvariant();
        var localPart = email.Split('@')[0];
        return !lower.Contains(email, StringComparison.Ordinal)
            && lower != localPart
            && !_commonWords.Contains(Core(lower, decodeSubstitutions: false))
            && !_commonWords.Contains(Core(lower, decodeSubstitutions: true))
            && !IsRepetition(lower);
    }

    /// <summary>Retire chiffres et signes en tête et en fin, puis garde les lettres.</summary>
    private static string Core(string lower, bool decodeSubstitutions)
    {
        var trimmed = lower.AsSpan().Trim("0123456789 !\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~€£§°");
        var core = new StringBuilder(trimmed.Length);
        foreach (var character in trimmed)
        {
            var letter = decodeSubstitutions ? Decode(character) : character;
            if (char.IsLetter(letter))
            {
                core.Append(letter);
            }
        }

        return core.ToString();
    }

    private static char Decode(char character) => character switch
    {
        '0' => 'o',
        '1' or '!' => 'i',
        '3' => 'e',
        '4' or '@' => 'a',
        '5' or '$' => 's',
        '7' => 't',
        _ => character,
    };

    /// <summary>« soleilsoleil », « abc123abc123 ».</summary>
    private static bool IsRepetition(string text) =>
        (text + text).IndexOf(text, 1, StringComparison.Ordinal) < text.Length;
}
