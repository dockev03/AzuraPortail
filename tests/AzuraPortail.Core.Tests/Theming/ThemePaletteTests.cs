using AzuraPortail.Core.Theming;
using Xunit;

namespace AzuraPortail.Core.Tests.Theming;

public sealed class ThemePaletteTests
{
    private const string PaleYellow = "#FFF4A3";

    public static TheoryData<string, string> Colors() => new()
    {
        { "#5B50E8", "#4338CA" },
        { "#FA7168", "#252027" },
        { PaleYellow, PaleYellow },
        { "#FFFFFF", "#FFFFFF" },
        { "#000000", "#000000" },
        { "#FF8F00", "#0B0B77" },
        { "#00FFFF", "#7F7F7F" },
    };

    [Theory]
    [MemberData(nameof(Colors))]
    public void Every_text_stays_readable_in_light_and_dark(string primary, string secondary)
    {
        var palette = ThemePalette.From(ThemeSettings.Default with { Primary = primary, Secondary = secondary });

        foreach (var variables in new[] { palette.Light, palette.Dark })
        {
            AssertReadable(variables, "--on-primary", "--color-primary-strong");
            AssertReadable(variables, "--on-secondary", "--color-secondary");
            for (var tile = 1; tile <= 4; tile++)
            {
                AssertReadable(variables, "--on-primary", $"--tile-{tile}-from");
                AssertReadable(variables, "--on-primary", $"--tile-{tile}-to");
            }

            foreach (var background in new[] { "--bg", "--surface-1", "--surface-2" })
            {
                AssertReadable(variables, "--text", background);
                AssertReadable(variables, "--text-muted", background);
                AssertReadable(variables, "--color-accent-text", background);
                AssertReadable(variables, "--state-live", background);
                AssertReadable(variables, "--state-soon", background);
                AssertReadable(variables, "--state-alert", background);
            }

            AssertReadable(variables, "--text", "--color-primary-soft");
        }
    }

    [Fact]
    public void Pale_yellow_is_adjusted_and_reported()
    {
        var palette = ThemePalette.From(ThemeSettings.Default with { Primary = PaleYellow, Secondary = PaleYellow });

        Assert.Equal([ThemeWarning.PrimaryAdjusted, ThemeWarning.SecondaryDarkened], palette.Warnings);
        Assert.Equal(PaleYellow, palette.Light["--color-primary"]);
        Assert.NotEqual(PaleYellow, palette.Light["--color-primary-strong"]);
    }

    [Theory]
    [InlineData("#FF0000", true)]
    [InlineData("#FF8F00", true)]
    [InlineData("#FA7168", true)]
    [InlineData("#1E66F5", false)]
    [InlineData("#E5007E", false)]
    [InlineData("#3A2A28", false)]
    public void Red_or_orange_primary_is_reported(string primary, bool alert)
    {
        var palette = ThemePalette.From(ThemeSettings.Default with { Primary = primary });

        Assert.Equal(alert, palette.Warnings.Contains(ThemeWarning.PrimaryLooksLikeAlert));
    }

    [Fact]
    public void Default_theme_keeps_the_documented_values()
    {
        var palette = ThemePalette.From(ThemeSettings.Default);

        Assert.Equal("#5B50E8", palette.Light["--color-primary-strong"]);
        Assert.Equal("#ECEDF7", palette.Light["--bg"]);
        Assert.Equal("#13121C", palette.Dark["--bg"]);
        Assert.Equal("#4338CA", palette.Light["--color-secondary"]);
        Assert.Empty(palette.Warnings);
        Assert.Equal("20px", palette.Shape["--radius-card"]);
    }

    [Fact]
    public void Css_applies_the_station_appearance_unless_the_person_chose()
    {
        var auto = ThemePalette.From(ThemeSettings.Default).ToCss();
        var dark = ThemePalette.From(ThemeSettings.Default with { Appearance = Appearance.Dark }).ToCss();

        Assert.Contains(":root:not([data-appearance])", auto);
        Assert.DoesNotContain(":root:not([data-appearance])", dark);
        Assert.StartsWith(":root {\n  --bg: #13121C;", dark);
        Assert.Contains(":root[data-appearance='light'] {\n  --bg: #ECEDF7;", dark);
    }

    [Theory]
    [InlineData("#FF0000", 120, "#00FF00")]
    [InlineData("#FF0000", -120, "#0000FF")]
    [InlineData("#808080", 90, "#808080")]
    public void Hue_rotation_keeps_saturation_and_lightness(string color, double degrees, string expected) =>
        Assert.Equal(expected, Rgb.Parse(color).RotateHue(degrees).ToString());

    [Theory]
    [InlineData("red")]
    [InlineData("#FFF")]
    [InlineData("#GGGGGG")]
    [InlineData("#FF8F00\n}")]
    public void Only_a_full_hex_color_is_accepted(string color) =>
        Assert.False((ThemeSettings.Default with { Primary = color }).IsValid);

    private static void AssertReadable(
        IReadOnlyDictionary<string, string> variables, string foreground, string background)
    {
        var contrast = Rgb.Parse(variables[foreground]).Contrast(Rgb.Parse(variables[background]));
        Assert.True(contrast >= ThemePalette.TextContrast, $"{foreground} sur {background} : {contrast:F2}");
    }
}
