namespace AzuraPortail.Core.Theming;

public enum Appearance
{
    Auto,
    Light,
    Dark,
}

public enum CornerRadius
{
    Small,
    Medium,
    Large,
}

public enum Density
{
    Compact,
    Comfortable,
    Spacious,
}

/// <summary>Les réglages de thème d'une station. Tout le reste est calculé (UI.md).</summary>
public sealed record ThemeSettings(
    string Primary,
    string Secondary,
    Appearance Appearance,
    CornerRadius Radius,
    Density Density)
{
    public static readonly ThemeSettings Default =
        new("#5B50E8", "#4338CA", Appearance.Auto, CornerRadius.Large, Density.Comfortable);

    public bool IsValid => Rgb.TryParse(Primary, out _) && Rgb.TryParse(Secondary, out _)
        && Enum.IsDefined(Appearance) && Enum.IsDefined(Radius) && Enum.IsDefined(Density);
}
