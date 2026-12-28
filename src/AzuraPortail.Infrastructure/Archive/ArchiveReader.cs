using AzuraPortail.Core.Archive;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Archive;

/// <summary>Son de l'archive entre deux instants, sans réencodage.</summary>
public sealed class ArchiveReader(PortalDbContext db, ArchiveStorage storage)
{
    /// <summary>Nul si la période touche un trou, ou n'est pas encore écrite. À libérer par l'appelant.</summary>
    public Task<Stream?> OpenAsync(ArchiveSpan span, CancellationToken cancellationToken) =>
        OpenAsync(db.ArchiveHours, span, cancellationToken);

    /// <summary>Comme ci-dessus, limité aux fichiers de la station.</summary>
    public Task<Stream?> OpenAsync(Guid stationId, ArchiveSpan span, CancellationToken cancellationToken) =>
        OpenAsync(db.ArchiveHours.Where(h => h.StationId == stationId), span, cancellationToken);

    private async Task<Stream?> OpenAsync(
        IQueryable<ArchiveHour> files, ArchiveSpan span, CancellationToken cancellationToken)
    {
        var from = span.Start.AddHours(-2); // Plus long qu'aucun fichier.
        var hours = await files.AsNoTracking()
            .Where(h => h.StartedAt >= from && h.StartedAt < span.End)
            .ToDictionaryAsync(h => h.Id, cancellationToken);
        var parts = ArchiveRules.Cover(
            hours.Values.Select(h => new ArchiveSource(h.Id, h.StartedAt, h.EndedAt)), span);
        if (parts is null)
        {
            return null;
        }

        var slices = new List<(string Path, long From, long To)>();
        try
        {
            foreach (var part in parts)
            {
                var path = storage.PathOf(hours[part.Id].StartedAt);
                var (first, last) = await ArchiveFile.LocateAsync(path, part.From, part.To, cancellationToken);
                slices.Add((path, first, last));
            }

            return new SlicedStream(slices);
        }
        catch (FileNotFoundException)
        {
            return null; // Effacé entre-temps, ou volume absent.
        }
    }
}

/// <summary>Plusieurs tranches de fichiers lues comme un seul, avec retour en arrière pour le lecteur du navigateur.</summary>
internal sealed class SlicedStream : Stream
{
    private readonly List<(FileStream File, long Start, long From, long Length)> _slices = [];
    private long _position;

    public SlicedStream(IEnumerable<(string Path, long From, long To)> slices)
    {
        try
        {
            foreach (var (path, from, to) in slices)
            {
                _slices.Add((ArchiveFile.Open(path), Length, from, to - from));
                Length += to - from;
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public override bool CanRead => true;

    public override bool CanSeek => true;

    public override bool CanWrite => false;

    public override long Length { get; }

    public override long Position
    {
        get => _position;
        set => _position = value;
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        foreach (var (file, start, from, length) in _slices)
        {
            var inside = _position - start;
            if (inside >= 0 && inside < length)
            {
                file.Position = from + inside;
                var read = await file.ReadAsync(
                    buffer[..(int)Math.Min(buffer.Length, length - inside)], cancellationToken);
                _position += read;
                return read;
            }
        }

        return 0;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override int Read(byte[] buffer, int offset, int count) =>
        ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override long Seek(long offset, SeekOrigin origin) => _position = origin switch
    {
        SeekOrigin.Begin => offset,
        SeekOrigin.Current => _position + offset,
        _ => Length + offset,
    };

    public override void Flush()
    {
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        foreach (var slice in _slices)
        {
            slice.File.Dispose();
        }

        base.Dispose(disposing);
    }
}
