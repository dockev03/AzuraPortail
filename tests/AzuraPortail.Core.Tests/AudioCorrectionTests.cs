using AzuraPortail.Core.Audio;
using Xunit;

namespace AzuraPortail.Core.Tests;

public sealed class AudioCorrectionTests
{
    private static readonly LoudnessTarget _target = new(-16, -1);

    private static AudioMeasure Measure(
        double? lufs = -16, double? peak = -3, int leading = 0, int trailing = 0, string? silent = null) =>
        new(lufs, peak, 60_000, leading, trailing, false, silent, []);

    [Fact]
    public void Sound_already_right_is_left_alone()
    {
        Assert.Null(AudioCorrection.For(Measure(), _target));
        Assert.Null(AudioCorrection.For(Measure(lufs: -16.4, leading: 300, trailing: 250), _target));
    }

    [Fact]
    public void Silent_sound_has_nothing_to_correct() =>
        Assert.Null(AudioCorrection.For(Measure(null, null, 60_000, 60_000), _target));

    [Theory]
    [InlineData(-23, -12, 7, false)]
    [InlineData(-9, 0.5, -7, false)]
    [InlineData(-20, -3, 4, true)]
    [InlineData(-30, -3, 8, true)] // 6 dB de limiteur au plus : la cible n'est pas atteinte
    [InlineData(-60, -45, 20, false)] // au-delà, du souffle
    [InlineData(-16.2, 0.4, 0, true)] // volume juste, crête trop haute
    public void Gain_reaches_the_target_without_crushing_the_sound(
        double lufs, double peak, double gain, bool limit)
    {
        var correction = AudioCorrection.For(Measure(lufs, peak), _target)!;

        Assert.Equal(gain, correction.GainDb, 6);
        Assert.Equal(limit, correction.Limit);
    }

    [Fact]
    public void Long_silences_are_cut_but_a_breath_is_kept()
    {
        var correction = AudioCorrection.For(Measure(leading: 1500, trailing: 2000), _target)!;

        Assert.Equal((1300, 58_200), (correction.StartMs, correction.EndMs));
        Assert.Equal(0, correction.GainDb);
    }

    [Fact]
    public void Copied_channel_counts_in_the_gain() =>
        Assert.Equal(-3.01, AudioCorrection.For(Measure(silent: AudioChannel.Left), _target)!.GainDb, 6);

    [Fact]
    public void Warnings_tell_what_is_left_to_check()
    {
        AudioVersion Version(AudioMeasure? measure)
        {
            var version = new AudioVersion
            {
                Number = 1,
                Origin = AudioOrigin.Upload,
                FileId = Guid.NewGuid(),
                OriginalName = "a.mp3",
                SizeBytes = 1,
            };
            if (measure is not null)
            {
                version.Apply(measure, _target.Lufs);
            }

            return version;
        }

        Assert.Empty(AudioCorrection.Warnings(Version(null), 10));
        Assert.Empty(AudioCorrection.Warnings(Version(Measure()), 62));
        Assert.Equal([AudioWarning.Duration], AudioCorrection.Warnings(Version(Measure()), 90));
        Assert.Equal([AudioWarning.Silent], AudioCorrection.Warnings(Version(Measure(null, null)), null));
        Assert.Equal(
            [AudioWarning.OffTarget, AudioWarning.Clipped, AudioWarning.SilentChannel],
            AudioCorrection.Warnings(
                Version(Measure(-22, silent: AudioChannel.Right) with { IsClipped = true }), null));
    }
}
