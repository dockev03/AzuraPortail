using System.Security.Cryptography;
using AzuraPortail.Core.Archive;

namespace AzuraPortail.Infrastructure.Archive;

/// <summary>Lecture d'un fichier de l'archive, trame par trame, sans décodage.</summary>
public static class ArchiveFile
{
    /// <summary>Partage large : le worker peut encore écrire le fichier, et la purge l'effacer.</summary>
    public static FileStream Open(string path) => new(
        path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, useAsync: true);

    public static async Task<(TimeSpan Duration, string Sha256)> MeasureAsync(
        string path, CancellationToken cancellationToken)
    {
        await using var file = Open(path);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var time = TimeSpan.Zero;
        await WalkAsync(file, hash, (_, end) =>
        {
            time = end;
            return true;
        }, cancellationToken);
        return (time, Convert.ToHexStringLower(hash.GetHashAndReset()));
    }

    /// <summary>Octets qui portent la période, à une trame près (26 ms).</summary>
    public static async Task<(long From, long To)> LocateAsync(
        string path, TimeSpan from, TimeSpan to, CancellationToken cancellationToken)
    {
        await using var file = Open(path);
        long? first = null;
        long last = 0;
        await WalkAsync(file, null, (offset, end) =>
        {
            if (end > from)
            {
                first ??= offset.Start;
            }

            if (first is not null)
            {
                last = offset.End;
            }

            return end < to;
        }, cancellationToken);
        return first is { } start ? (start, last) : (0, 0);
    }

    /// <param name="onFrame">Place de la trame et instant de sa fin ; faux arrête la lecture.</param>
    private static async Task WalkAsync(
        FileStream file,
        IncrementalHash? hash,
        Func<(long Start, long End), TimeSpan, bool> onFrame,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[1 << 20];
        var kept = 0;
        long position = 0;
        long samples = 0;
        while (true)
        {
            var read = await file.ReadAsync(buffer.AsMemory(kept), cancellationToken);
            hash?.AppendData(buffer, kept, read);
            var length = kept + read;
            var at = 0;
            while (length - at >= Mp3Header.Size)
            {
                if (Mp3Header.Read(buffer.AsSpan(at, length - at)) is not { } header)
                {
                    at++; // Écriture coupée par un arrêt brutal : on cherche la trame suivante.
                    continue;
                }

                if (length - at < header.Length)
                {
                    break;
                }

                samples += header.Samples;
                var end = TimeSpan.FromTicks(samples * TimeSpan.TicksPerSecond / header.SampleRate);
                if (!onFrame((position + at, position + at + header.Length), end))
                {
                    return;
                }

                at += header.Length;
            }

            if (read == 0)
            {
                return;
            }

            buffer.AsSpan(at, length - at).CopyTo(buffer);
            kept = length - at;
            position += at;
        }
    }
}
