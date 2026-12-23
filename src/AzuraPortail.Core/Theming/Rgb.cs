using System.Globalization;

namespace AzuraPortail.Core.Theming;

/// <summary>Couleur opaque « #RRGGBB » et calculs de contraste du WCAG 2.2.</summary>
public readonly record struct Rgb(byte R, byte G, byte B)
{
    public static readonly Rgb White = new(255, 255, 255);

    public static readonly Rgb Black = new(0, 0, 0);

    public static bool TryParse(string? text, out Rgb color)
    {
        color = default;
        if (text is not ['#', .. var hex] || hex.Length != 6 || !hex.All(char.IsAsciiHexDigit))
        {
            return false;
        }

        var value = int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        color = new((byte)(value >> 16), (byte)(value >> 8), (byte)value);
        return true;
    }

    public static Rgb Parse(string text) =>
        TryParse(text, out var color) ? color : throw new FormatException($"Couleur attendue : #RRGGBB, reçu '{text}'.");

    public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";

    public double Luminance => 0.2126 * Linear(R) + 0.7152 * Linear(G) + 0.0722 * Linear(B);

    /// <summary>De 1 (identiques) à 21 (noir sur blanc).</summary>
    public double Contrast(Rgb other)
    {
        var (a, b) = (Luminance, other.Luminance);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    /// <summary><paramref name="amount"/> de 0 (cette couleur) à 1 (l'autre).</summary>
    public Rgb Mix(Rgb other, double amount) => new(
        Channel(R, other.R, amount),
        Channel(G, other.G, amount),
        Channel(B, other.B, amount));

    /// <summary>
    /// La couleur la plus proche, tirée vers <paramref name="toward"/>, qui atteint le contraste voulu avec
    /// chacun des <paramref name="backgrounds"/>.
    /// </summary>
    public Rgb Readable(Rgb toward, double minimum, params ReadOnlySpan<Rgb> backgrounds)
    {
        for (var step = 0; step <= 100; step++)
        {
            var candidate = Mix(toward, step / 100d);
            var readable = true;
            foreach (var background in backgrounds)
            {
                readable &= candidate.Contrast(background) >= minimum;
            }

            if (readable)
            {
                return candidate;
            }
        }

        return toward;
    }

    private static byte Channel(byte from, byte to, double amount) =>
        (byte)Math.Round(from + (to - from) * amount);

    private static double Linear(byte channel)
    {
        var value = channel / 255d;
        return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }
}
