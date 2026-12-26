using System.Buffers.Binary;

namespace AzuraCastSimulator;

/// <summary>Son fabriqué pour un titre simulé : une note par titre, une intro et une fin plus douces.</summary>
public static class SimSound
{
    private const int Rate = 8000;

    private const int HeaderBytes = 44;

    public static byte[] Wav(SimMedia media)
    {
        var samples = (int)(media.Length * Rate);
        var file = new byte[HeaderBytes + (samples * 2)];
        var span = file.AsSpan();
        "RIFF"u8.CopyTo(span);
        BinaryPrimitives.WriteInt32LittleEndian(span[4..], file.Length - 8);
        "WAVEfmt "u8.CopyTo(span[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(span[20..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(span[22..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(span[24..], Rate);
        BinaryPrimitives.WriteInt32LittleEndian(span[28..], Rate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(span[32..], 2);
        BinaryPrimitives.WriteInt16LittleEndian(span[34..], 16);
        "data"u8.CopyTo(span[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[40..], samples * 2);

        var note = 220 * Math.Pow(2, media.Id % 12 / 12.0);
        for (var i = 0; i < samples; i++)
        {
            var at = (double)i / Rate;
            var edge = Math.Min(1, 0.2 + (Math.Min(at, media.Length - at) / 12));
            var beat = 0.6 + (0.4 * Math.Abs(Math.Sin(Math.PI * at)));
            BinaryPrimitives.WriteInt16LittleEndian(
                span[(HeaderBytes + (i * 2))..], (short)(12_000 * edge * beat * Math.Sin(2 * Math.PI * note * at)));
        }

        return file;
    }
}
