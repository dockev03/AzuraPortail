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

    /// <summary>Même saturation et même clarté (TSL), teinte tournée. Un gris reste gris.</summary>
    public Rgb RotateHue(double degrees)
    {
        double max = Math.Max(R, Math.Max(G, B)), min = Math.Min(R, Math.Min(G, B)), chroma = max - min;
        if (chroma == 0)
        {
            return this;
        }

        var sector = max == R ? (G - B) / chroma : max == G ? (B - R) / chroma + 2 : (R - G) / chroma + 4;
        var hue = ((sector + degrees / 60) % 6 + 6) % 6;
        var middle = chroma * (1 - Math.Abs(hue % 2 - 1));
        var (r, g, b) = (int)hue switch
        {
            0 => (chroma, middle, 0d),
            1 => (middle, chroma, 0d),
            2 => (0d, chroma, middle),
            3 => (0d, middle, chroma),
            4 => (middle, 0d, chroma),
            _ => (chroma, 0d, middle),
        };
        return new((byte)Math.Round(r + min), (byte)Math.Round(g + min), (byte)Math.Round(b + min));
    }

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
