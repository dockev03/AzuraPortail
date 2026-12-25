namespace AzuraPortail.Core.Archive;

/// <summary>En-tête d'une trame MPEG de couche III : tout ce qu'il faut pour couper et dater sans décoder.</summary>
public readonly record struct Mp3Header(int Length, int Samples, int SampleRate)
{
    public const int Size = 4;

    /// <summary>La plus longue trame possible, 320 kbit/s à 32 kHz.</summary>
    public const int MaxLength = 1441;

    private static readonly int[] _rates = [44100, 48000, 32000];
    private static readonly int[] _mpeg1 = [32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320];
    private static readonly int[] _mpeg2 = [8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160];

    public static Mp3Header? Read(ReadOnlySpan<byte> data)
    {
        if (data.Length < Size || data[0] != 0xFF || (data[1] & 0xE0) != 0xE0 || (data[1] & 0x06) != 0x02)
        {
            return null;
        }

        var version = (data[1] >> 3) & 3; // 3 : MPEG 1, 2 : MPEG 2, 0 : MPEG 2.5, 1 : réservé.
        var bitrate = data[2] >> 4;
        var rate = (data[2] >> 2) & 3;
        if (version == 1 || bitrate is 0 or 15 || rate == 3)
        {
            return null;
        }

        var sampleRate = _rates[rate] / (version switch { 3 => 1, 2 => 2, _ => 4 });
        var samples = version == 3 ? 1152 : 576;
        var kilobits = (version == 3 ? _mpeg1 : _mpeg2)[bitrate - 1];
        var padding = (data[2] >> 1) & 1;
        return new((samples / 8 * kilobits * 1000 / sampleRate) + padding, samples, sampleRate);
    }
}

/// <summary>
/// Découpe un flux MP3 reçu par morceaux. Une trame n'est rendue que si la suivante commence bien après elle :
/// un son abîmé ou pris en route est ignoré jusqu'à la prochaine trame sûre.
/// </summary>
public sealed class Mp3Splitter
{
    private byte[] _data = new byte[64 * 1024];
    private int _length;

    public void Reset() => _length = 0;

    /// <param name="chunk">Octets reçus.</param>
    /// <param name="onFrame">Appelé pour chaque trame. Les octets ne valent que pendant l'appel.</param>
    public void Push(ReadOnlySpan<byte> chunk, FrameHandler onFrame)
    {
        if (_length + chunk.Length > _data.Length)
        {
            Array.Resize(ref _data, Math.Max(_data.Length * 2, _length + chunk.Length));
        }

        chunk.CopyTo(_data.AsSpan(_length));
        _length += chunk.Length;
        var position = 0;
        while (_length - position >= Mp3Header.Size)
        {
            var rest = _data.AsSpan(position, _length - position);
            if (Mp3Header.Read(rest) is not { } header)
            {
                position++;
                continue;
            }

            if (rest.Length < header.Length + Mp3Header.Size)
            {
                break;
            }

            if (Mp3Header.Read(rest[header.Length..]) is not { } next || next.SampleRate != header.SampleRate)
            {
                position++;
                continue;
            }

            onFrame(rest[..header.Length], header);
            position += header.Length;
        }

        _data.AsSpan(position, _length - position).CopyTo(_data);
        _length -= position;
    }

    public delegate void FrameHandler(ReadOnlySpan<byte> frame, Mp3Header header);
}
