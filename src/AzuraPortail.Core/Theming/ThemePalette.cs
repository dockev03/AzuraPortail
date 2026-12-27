using System.Text;

namespace AzuraPortail.Core.Theming;

/// <summary>Ce que les réglages signalent à l'admin.</summary>
public enum ThemeWarning
{
    /// <summary>La couleur principale est ajustée là où elle porte un texte ou une information.</summary>
    PrimaryAdjusted,

    /// <summary>La couleur secondaire est assombrie pour que le blanc y reste lisible.</summary>
    SecondaryDarkened,

    /// <summary>Rouge ou orange : se confond avec les couleurs d'alerte.</summary>
    PrimaryLooksLikeAlert,
}

/// <summary>Nuances calculées à partir de deux couleurs, en clair et en sombre.</summary>
public sealed class ThemePalette
{
    /// <summary>Contraste exigé pour un texte.</summary>
    public const double TextContrast = 4.5;

    private static readonly Rgb _lightBackground = Rgb.Parse("#ECEDF7");
    private static readonly Rgb _lightSurface = Rgb.Parse("#FFFFFF");
    private static readonly Rgb _lightSurface2 = Rgb.Parse("#F4F4FB");
    private static readonly Rgb _lightText = Rgb.Parse("#1F1D33");
    private static readonly Rgb _lightMuted = Rgb.Parse("#5F5C77");
    private static readonly Rgb _darkBackground = Rgb.Parse("#13121C");
    private static readonly Rgb _darkSurface = Rgb.Parse("#1E1C2B");
    private static readonly Rgb _darkSurface2 = Rgb.Parse("#282538");
    private static readonly Rgb _darkText = Rgb.Parse("#F3F2FA");
    private static readonly Rgb _darkMuted = Rgb.Parse("#ADA9C4");

    private ThemePalette(ThemeSettings settings)
    {
        Settings = settings;
        var primary = Rgb.Parse(settings.Primary);
        var secondary = Rgb.Parse(settings.Secondary);

        var strong = primary.Readable(Rgb.Black, TextContrast, Rgb.White);
        var buttons = secondary.Readable(Rgb.Black, TextContrast, Rgb.White);
        var tiles = Tiles(primary);

        var warnings = new List<ThemeWarning>();
        if (strong != primary)
        {
            warnings.Add(ThemeWarning.PrimaryAdjusted);
        }

        if (buttons != secondary)
        {
            warnings.Add(ThemeWarning.SecondaryDarkened);
        }

        if (LooksLikeAlert(primary))
        {
            warnings.Add(ThemeWarning.PrimaryLooksLikeAlert);
        }

        Warnings = warnings;
        Light = Variables(
            primary, strong, buttons, tiles,
            _lightBackground, _lightSurface, _lightSurface2, _lightText, _lightMuted,
            _lightSurface.Mix(primary, 0.18), Rgb.Black);
        Dark = Variables(
            primary, strong, buttons, tiles,
            _darkBackground, _darkSurface, _darkSurface2, _darkText, _darkMuted,
            _darkSurface.Mix(primary, 0.18), Rgb.White);
    }

    public ThemeSettings Settings { get; }

    public IReadOnlyList<ThemeWarning> Warnings { get; }

    public IReadOnlyDictionary<string, string> Light { get; }

    public IReadOnlyDictionary<string, string> Dark { get; }

    /// <summary>Arrondis, densité et couleurs d'état, identiques en clair et en sombre.</summary>
    public IReadOnlyDictionary<string, string> Shape => new Dictionary<string, string>
    {
        ["--radius-card"] = Settings.Radius switch { CornerRadius.Small => "6px", CornerRadius.Medium => "12px", _ => "20px" },
        ["--radius-block"] = Settings.Radius switch { CornerRadius.Small => "4px", CornerRadius.Medium => "8px", _ => "14px" },
        ["--radius-control"] = Settings.Radius switch { CornerRadius.Small => "4px", CornerRadius.Medium => "10px", _ => "999px" },
        ["--space"] = Settings.Density switch { Density.Compact => "12px", Density.Spacious => "24px", _ => "16px" },
        ["--control-height"] = Settings.Density switch { Density.Compact => "32px", Density.Spacious => "44px", _ => "38px" },
    };

    public static ThemePalette From(ThemeSettings settings) => new(settings);

    /// <summary>
    /// Feuille de style servie avant l'affichage. L'attribut « data-appearance » de la racine porte le choix de
    /// la personne ; sans lui, celui de la station s'applique.
    /// </summary>
    public string ToCss()
    {
        var css = new StringBuilder();
        var station = Settings.Appearance == Appearance.Dark ? Dark : Light;
        Block(css, ":root", station, Shape);
        Block(css, ":root[data-appearance='light']", Light);
        Block(css, ":root[data-appearance='dark']", Dark);
        css.Append("@media (prefers-color-scheme: dark) {\n");
        if (Settings.Appearance == Appearance.Auto)
        {
            Block(css, ":root:not([data-appearance])", Dark);
        }

        Block(css, ":root[data-appearance='auto']", Dark);
        css.Append("}\n@media (prefers-color-scheme: light) {\n");
        Block(css, ":root[data-appearance='auto']", Light);
        css.Append("}\n");
        return css.ToString();
    }

    private static Dictionary<string, string> Variables(
        Rgb primary, Rgb strong, Rgb buttons, IReadOnlyList<(Rgb From, Rgb To)> tiles,
        Rgb background, Rgb surface, Rgb surface2, Rgb text, Rgb muted,
        Rgb soft, Rgb towardText)
    {
        // Icône ou trait porteur d'information, et lien : lisible sur chacun des fonds.
        var accent = primary.Readable(towardText, TextContrast, background, surface, surface2);
        var variables = new Dictionary<string, string>
        {
            ["--bg"] = background.ToString(),
            ["--surface-1"] = surface.ToString(),
            ["--surface-2"] = surface2.ToString(),
            ["--text"] = text.ToString(),
            ["--text-muted"] = muted.ToString(),
            ["--color-primary"] = primary.ToString(),
            ["--color-primary-strong"] = strong.ToString(),
            ["--color-primary-soft"] = soft.ToString(),
            ["--color-accent-text"] = accent.ToString(),
            ["--color-secondary"] = buttons.ToString(),
            ["--on-primary"] = Rgb.White.ToString(),
            ["--on-secondary"] = Rgb.White.ToString(),
            // Logo à afficher quand la station en a deux.
            ["--logo-light-display"] = towardText == Rgb.Black ? "block" : "none",
            ["--logo-dark-display"] = towardText == Rgb.Black ? "none" : "block",
            // Les couleurs d'état ne suivent pas le thème.
            ["--state-live"] = towardText == Rgb.Black ? "#1B6E3A" : "#6FD79A",
            ["--state-soon"] = towardText == Rgb.Black ? "#8A5300" : "#FFC266",
            ["--state-alert"] = towardText == Rgb.Black ? "#B3261E" : "#FF8A80",
        };

        // Dégradés des tuiles : du texte blanc y reste lisible d'un bout à l'autre.
        for (var i = 0; i < tiles.Count; i++)
        {
            variables[$"--tile-{i + 1}-from"] = tiles[i].From.ToString();
            variables[$"--tile-{i + 1}-to"] = tiles[i].To.ToString();
        }

        return variables;
    }

    /// <summary>Quatre teintes tournées autour de la couleur principale (ADR-68).</summary>
    private static (Rgb From, Rgb To)[] Tiles(Rgb primary) =>
    [
        .. new[] { -28d, 28d, 100d, 145d }.Select(degrees =>
        {
            var from = primary.RotateHue(degrees).Readable(Rgb.Black, TextContrast, Rgb.White);
            return (from, from.Mix(Rgb.Black, 0.25));
        }),
    ];

    private static void Block(StringBuilder css, string selector, params IReadOnlyDictionary<string, string>[] groups)
    {
        css.Append(selector).Append(" {\n");
        foreach (var group in groups)
        {
            foreach (var (name, value) in group)
            {
                css.Append("  ").Append(name).Append(": ").Append(value).Append(";\n");
            }
        }

        css.Append("}\n");
    }

    private static bool LooksLikeAlert(Rgb color)
    {
        var (max, min) = (Math.Max(color.R, Math.Max(color.G, color.B)), Math.Min(color.R, Math.Min(color.G, color.B)));
        if (max < 90 || (max - min) / (double)max < 0.45 || color.R != max)
        {
            return false;
        }

        // Teinte en degrés quand le rouge domine : de -20 (rouge rosé) à 40 (orange).
        var hue = 60d * (color.G - color.B) / (max - min);
        return hue is >= -20 and <= 40;
    }
}
