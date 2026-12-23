using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace AzuraPortail.Core.Theming;

/// <summary>
/// Fichier de thème, au format d'OnAir-Desk (THE-04). Son schéma est strict : l'export n'écrit que « name »
/// et « colors ». L'import accepte en plus « radius » et « density », propres au portail.
/// </summary>
public sealed record ThemeFile(ThemeSettings Settings, bool IgnoredColors)
{
    public const int MaxBytes = 4 * 1024;

    public const int MaxNameLength = 40;

    private static readonly JsonWriterOptions _writer = new()
    {
        Indented = true,
        // Fichier téléchargé, jamais inséré dans une page : les accents restent lisibles.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static byte[] Write(string stationName, ThemeSettings theme)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(buffer, _writer))
        {
            json.WriteStartObject();
            json.WriteString("name", Shorten(stationName));
            json.WriteStartObject("colors");
            json.WriteString("primary", theme.Primary.ToUpperInvariant());
            json.WriteString("secondary", theme.Secondary.ToUpperInvariant());
            json.WriteEndObject();
            json.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>
    /// Nul si le fichier est refusé. Ce que le fichier ne dit pas (apparence, arrondis, densité) reste celui de
    /// <paramref name="current"/>. « background » et « text » sont contrôlés puis ignorés.
    /// </summary>
    public static ThemeFile? Read(ReadOnlyMemory<byte> file, ThemeSettings current)
    {
        if (file.Length > MaxBytes)
        {
            return null;
        }

        // Marque d'ordre des octets : ajoutée par certains éditeurs.
        if (file.Span.StartsWith(Encoding.UTF8.Preamble))
        {
            file = file[Encoding.UTF8.Preamble.Length..];
        }

        try
        {
            using var document = JsonDocument.Parse(file);
            return Read(document.RootElement, current);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static ThemeFile? Read(JsonElement root, ThemeSettings current)
    {
        if (!HasOnly(root, "name", "colors", "radius", "density")
            || !root.TryGetProperty("name", out var name) || !IsName(name.GetString())
            || !root.TryGetProperty("colors", out var colors)
            || !HasOnly(colors, "primary", "secondary", "background", "text"))
        {
            return null;
        }

        var ignored = false;
        foreach (var color in colors.EnumerateObject())
        {
            if (!Rgb.TryParse(color.Value.GetString(), out _))
            {
                return null;
            }

            ignored |= color.Name is "background" or "text";
        }

        if (!colors.TryGetProperty("primary", out var primary) || !colors.TryGetProperty("secondary", out var secondary))
        {
            return null;
        }

        var radius = current.Radius;
        var density = current.Density;
        if ((root.TryGetProperty("radius", out var value) && !TryName(value, out radius))
            || (root.TryGetProperty("density", out value) && !TryName(value, out density)))
        {
            return null;
        }

        return new(
            current with
            {
                Primary = primary.GetString()!.ToUpperInvariant(),
                Secondary = secondary.GetString()!.ToUpperInvariant(),
                Radius = radius,
                Density = density,
            },
            ignored);
    }

    /// <summary>Objet sans champ inconnu ni répété.</summary>
    private static bool HasOnly(JsonElement element, params string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        return element.EnumerateObject().All(p => names.Contains(p.Name, StringComparer.Ordinal) && seen.Add(p.Name));
    }

    private static bool IsName(string? name) =>
        name?.Trim() is { Length: > 0 and <= MaxNameLength } trimmed && !trimmed.Any(char.IsControl);

    /// <summary>Le nom écrit en minuscules, jamais sa valeur numérique.</summary>
    private static bool TryName<T>(JsonElement element, out T value)
        where T : struct, Enum
    {
        var text = element.GetString();
        foreach (var candidate in Enum.GetValues<T>())
        {
            if (string.Equals(candidate.ToString().ToLowerInvariant(), text, StringComparison.Ordinal))
            {
                value = candidate;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string Shorten(string name)
    {
        var shortened = new StringBuilder();
        foreach (var rune in name.Trim().EnumerateRunes())
        {
            // Jamais de caractère coupé en deux.
            if (shortened.Length + rune.Utf16SequenceLength > MaxNameLength)
            {
                break;
            }

            shortened.Append(rune.ToString());
        }

        return shortened.ToString().TrimEnd();
    }
}
