using System.Runtime.InteropServices;
using AzuraPortail.Core.Audio;

namespace AzuraPortail.Infrastructure.Audio;

/// <summary>Lecture des échantillons décodés (stéréo, 32 bits flottants), au fil de l'eau.</summary>
internal sealed class SampleScan(int sampleRate)
{
    private const int FrameBytes = 2 * sizeof(float);

    /// <summary>Pleine échelle, à l'arrondi du décodage près.</summary>
    private const float FullScale = 0.999f;

    /// <summary>Échantillons de suite à pleine échelle qui font un plateau.</summary>
    private const int FlatSamples = 3;

    /// <summary>Un plateau isolé ne s'entend pas.</summary>
    private const int ClippedPlateaus = 10;

    /// <summary>Écart de 20 dB : une piste presque vide face à une autre qui ne l'est pas.</summary>
    private const float ChannelRatio = 10;

    private static readonly float _silence = (float)Math.Pow(10, AudioCorrection.SilenceDb / 20);

    private readonly List<short> _windows = [];

    private readonly float[] _channelPeaks = new float[2];

    private readonly int[] _flat = new int[2];

    private int _plateaus;

    private float _windowPeak;

    /// <summary>Fin de la fenêtre en cours, sans dérive quand la fréquence ne se divise pas juste.</summary>
    private long _windowEnd = sampleRate / AudioRules.FinePeaksPerSecond;

    private long _first = -1;

    private long _last = -1;

    public long Frames { get; private set; }

    public TimeSpan Duration => TimeSpan.FromSeconds((double)Frames / sampleRate);

    public async Task ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        var buffer = new byte[64 * 1024];
        var pending = 0;
        int read;
        while ((read = await stream.ReadAsync(buffer.AsMemory(pending), cancellationToken)) > 0)
        {
            var available = pending + read;
            var whole = available - (available % FrameBytes);
            Add(MemoryMarshal.Cast<byte, float>(buffer.AsSpan(0, whole)));
            buffer.AsSpan(whole, available - whole).CopyTo(buffer);
            pending = available - whole;
        }

        // La dernière fenêtre est rarement pleine.
        if (_windowPeak > 0 || _windows.Count == 0)
        {
            _windows.Add(ToShort(_windowPeak));
        }
    }

    public AudioMeasure ToMeasure(double? lufs, double? peakDb)
    {
        var (left, right) = (_channelPeaks[0], _channelPeaks[1]);
        return new(
            lufs,
            peakDb,
            Milliseconds(Frames),
            Milliseconds(_first < 0 ? Frames : _first),
            Milliseconds(_last < 0 ? Frames : Frames - _last - 1),
            _plateaus >= ClippedPlateaus,
            left < _silence && right > left * ChannelRatio && right >= _silence ? AudioChannel.Left
                : right < _silence && left > right * ChannelRatio && left >= _silence ? AudioChannel.Right
                : null,
            AudioRules.Downsample(_windows));
    }

    /// <summary>Forme d'onde fine : une crête de 0 à 255 toutes les 20 ms.</summary>
    public byte[] FinePeaks() => AudioRules.Downsample(_windows, _windows.Count);

    private void Add(ReadOnlySpan<float> samples)
    {
        for (var i = 0; i < samples.Length; i += 2)
        {
            var peak = Math.Max(Level(samples[i], 0), Level(samples[i + 1], 1));
            if (peak >= _silence)
            {
                _first = _first < 0 ? Frames : _first;
                _last = Frames;
            }

            _windowPeak = Math.Max(_windowPeak, peak);
            if (++Frames == _windowEnd)
            {
                _windows.Add(ToShort(_windowPeak));
                _windowEnd = (_windows.Count + 1L) * sampleRate / AudioRules.FinePeaksPerSecond;
                _windowPeak = 0;
            }
        }
    }

    private float Level(float sample, int channel)
    {
        // Un WAV flottant peut contenir n'importe quoi, « pas un nombre » compris.
        var level = float.IsFinite(sample) ? Math.Abs(sample) : 0;
        _channelPeaks[channel] = Math.Max(_channelPeaks[channel], level);
        _flat[channel] = level >= FullScale ? _flat[channel] + 1 : 0;
        if (_flat[channel] == FlatSamples)
        {
            _plateaus++;
        }

        return level;
    }

    private int Milliseconds(long frames) => (int)(frames * 1000 / sampleRate);

    private static short ToShort(float level) => (short)(Math.Min(level, 1) * short.MaxValue);
}
