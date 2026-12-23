using System.Collections.Concurrent;

namespace AzuraCastSimulator;

/// <summary>Morceaux reçus par envoi. Seules les tailles sont retenues.</summary>
public sealed class SimUploads
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<int, long>> _uploads = new();

    public (int Count, long Bytes) Add(string identifier, int number, long size)
    {
        var chunks = _uploads.GetOrAdd(identifier, _ => new());
        chunks[number] = size;
        return (chunks.Count, chunks.Values.Sum());
    }

    public void Remove(string identifier) => _uploads.TryRemove(identifier, out _);
}
