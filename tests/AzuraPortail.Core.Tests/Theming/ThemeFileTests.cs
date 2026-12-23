using System.Text;
using AzuraPortail.Core.Theming;
using Xunit;

namespace AzuraPortail.Core.Tests.Theming;

public sealed class ThemeFileTests
{
    private const string Colors = """ "colors":{"primary":"#FF8F00","secondary":"#0B0B77"} """;

    private static ThemeFile? Read(string json) => ThemeFile.Read(Encoding.UTF8.GetBytes(json), ThemeSettings.Default);

    [Fact]
    public void OnAir_Desk_file_keeps_appearance_shape_and_density()
    {
        var file = Read("""{"name":"Vichy Radio",""" + Colors + "}");

        Assert.Equal(ThemeSettings.Default with { Primary = "#FF8F00", Secondary = "#0B0B77" }, file!.Settings);
        Assert.False(file.IgnoredColors);
    }

    [Fact]
    public void Portal_fields_are_applied_and_extra_colors_ignored()
    {
        var file = Read("""
            {"name":"x","radius":"small","density":"spacious",
             "colors":{"primary":"#FF8F00","secondary":"#0B0B77","background":"#000000","text":"#FFFFFF"}}
            """);

        Assert.Equal(CornerRadius.Small, file!.Settings.Radius);
        Assert.Equal(Density.Spacious, file.Settings.Density);
        Assert.True(file.IgnoredColors);
    }

    [Theory]
    [InlineData("pas du json")]
    [InlineData("[]")]
    [InlineData("""{"name":"x"}""")]
    [InlineData("""{"name":"x","colors":{"primary":"#FF8F00"}}""")]
    [InlineData("""{"name":"x","colors":{"primary":"red","secondary":"#000000"}}""")]
    [InlineData("""{"name":"x","colors":{"primary":"#FF8F00;}body{","secondary":"#000000"}}""")]
    [InlineData("""{"name":"x","colors":{"primary":1,"secondary":"#000000"}}""")]
    [InlineData("""{"name":"","colors":{"primary":"#FF8F00","secondary":"#000000"}}""")]
    [InlineData("""{"name":"x","extra":1,"colors":{"primary":"#FF8F00","secondary":"#000000"}}""")]
    [InlineData("""{"name":"x","name":"y","colors":{"primary":"#FF8F00","secondary":"#000000"}}""")]
    [InlineData("""{"name":"x","radius":"2","colors":{"primary":"#FF8F00","secondary":"#000000"}}""")]
    public void Invalid_files_are_refused(string json) => Assert.Null(Read(json));

    [Fact]
    public void Oversized_file_is_refused() =>
        Assert.Null(Read("""{"name":"x",""" + Colors + "}" + new string(' ', ThemeFile.MaxBytes)));

    [Fact]
    public void Written_file_can_be_read_back_and_its_name_is_shortened()
    {
        var written = ThemeFile.Write(new string('é', 39) + "🎙 en trop", ThemeSettings.Default);

        var text = Encoding.UTF8.GetString(written);
        Assert.Contains("\"" + new string('é', 39) + "\"", text);
        Assert.Equal(ThemeSettings.Default, ThemeFile.Read(written, ThemeSettings.Default)!.Settings);
    }
}
