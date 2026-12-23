using AzuraPortail.Core.Audio;
using Xunit;

namespace AzuraPortail.Core.Tests;

public sealed class AudioRulesTests
{
    [Theory]
    [InlineData("Météo du matin.mp3", "Météo du matin")]
    [InlineData(@"C:\sons\flash.info.wav", "flash.info")]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData(".mp3", ".mp3")]
    [InlineData("a/", "son")]
    public void Title_comes_from_the_file_name_without_path_or_extension(string fileName, string title) =>
        Assert.Equal(title, AudioRules.TitleFrom(fileName));

    [Fact]
    public void Waveform_keeps_the_highest_peak_of_each_slice()
    {
        short[] windows = [0, short.MaxValue, 0, 0];

        Assert.Equal([255, 0], AudioRules.Downsample(windows, 2));
        Assert.Equal([0, 255, 0, 0], AudioRules.Downsample(windows, 10));
        Assert.Empty(AudioRules.Downsample([], 10));
    }
}
