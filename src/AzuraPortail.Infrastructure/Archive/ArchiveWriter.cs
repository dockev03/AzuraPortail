using System.Security.Cryptography;
using AzuraPortail.Core.Archive;
using Microsoft.Extensions.Options;

namespace AzuraPortail.Infrastructure.Archive;

/// <summary>Fichier tel que l'enregistreur le connaît. <paramref name="Sha256"/> nul : encore ouvert.</summary>
public sealed record ArchiveFileState(Guid Id, DateTimeOffset Start, TimeSpan Duration, string? Sha256);

/// <summary>Trou tel que l'enregistreur le connaît. Fin égale au début : la reprise l'a effacé.</summary>
public sealed record ArchiveGapState(Guid Id, DateTimeOffset Start, DateTimeOffset? End, string Cause);

public sealed record ArchiveChanges(IReadOnlyList<ArchiveFileState> Files, IReadOnlyList<ArchiveGapState> Gaps);

/// <summary>
/// Range les trames reçues en fichiers datés et mesure les trous. Ne connaît ni le réseau ni la base : les deux
/// peuvent tomber. L'heure d'un fichier vient de l'arrivée de ses trames, moins l'avance envoyée par Icecast.
/// </summary>
public sealed class ArchiveWriter(ArchiveStorage storage, IOptions<ArchiveOptions> options) : IDisposable
{
    /// <summary>Un trou plus jeune n'est pas encore annoncé : la reprise peut le combler.</summary>
    private static readonly TimeSpan _announceAfter = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan _spaceInterval = TimeSpan.FromSeconds(30);

    /// <summary>Au-delà, l'horloge du serveur a reculé : mieux vaut un doublon qu'un son jeté.</summary>
    private static readonly TimeSpan _maxOverlap = TimeSpan.FromMinutes(1);

    private readonly Lock _lock = new();
    private readonly Dictionary<Guid, ArchiveFileState> _files = [];
    private readonly Dictionary<Guid, ArchiveGapState> _gaps = [];

    // Début de fichier pas encore daté.
    private readonly List<byte[]> _waiting = [];
    private long _waitingSamples;
    private int _rate;
    private DateTimeOffset _firstArrival;
    private DateTimeOffset _estimate;

    private FileStream? _file;
    private IncrementalHash? _hash;
    private ArchiveFileState? _current;
    private long _samples;
    private bool _isBroken;
    private DateTimeOffset _cutAt;
    private DateTimeOffset _flushedAt;
    private DateTimeOffset _spaceAt;

    private DateTimeOffset? _end;
    private ArchiveGapState? _missing;
    private ArchiveGapState? _fallback;

    /// <summary>Repli signalé pendant l'attente : il a commencé avec le fichier, pas encore daté.</summary>
    private Guid? _undatedFallback;

    /// <summary>
    /// Reprend après un arrêt. <paramref name="lastEnd"/> : fin du dernier fichier présent, nulle au tout premier
    /// démarrage.
    /// </summary>
    public void Resume(DateTimeOffset? lastEnd, DateTimeOffset now)
    {
        lock (_lock)
        {
            _end = lastEnd ?? now;
            OpenMissing(lastEnd is null ? ArchiveGapCause.Stream : ArchiveGapCause.Stopped);
        }
    }

    public void Add(ReadOnlySpan<byte> frame, Mp3Header header, DateTimeOffset now)
    {
        lock (_lock)
        {
            if (_rate != header.SampleRate && _rate != 0)
            {
                Close(now);
            }

            _rate = header.SampleRate;
            if (_file is null)
            {
                Wait(frame, header, now);
                return;
            }

            Write(frame, header);
            _end = _current!.Start + _current.Duration;
            if (now - _flushedAt >= TimeSpan.FromSeconds(1))
            {
                _file.Flush();
                _flushedAt = now;
            }

            if (_end >= _cutAt)
            {
                Close(now);
            }
            else if (now - _spaceAt >= _spaceInterval)
            {
                CheckSpace(now);
            }
        }
    }

    /// <summary>Le son n'arrive plus : le fichier est fermé et un trou commence à sa fin.</summary>
    public void Lose(DateTimeOffset now, string cause)
    {
        lock (_lock)
        {
            Close(now);
            EndFallback(_end ?? now);
            OpenMissing(cause);
        }
    }

    public void SetFallback(bool active, DateTimeOffset now)
    {
        lock (_lock)
        {
            if (!active)
            {
                EndFallback(now);
            }
            else if (_fallback is null)
            {
                _fallback = new(Guid.CreateVersion7(), Truncate(now), null, ArchiveGapCause.Fallback);
                _gaps[_fallback.Id] = _fallback;
                _undatedFallback = _waiting.Count > 0 ? _fallback.Id : null;
            }
        }
    }

    /// <summary>Ce qui reste à inscrire en base. À rendre par <see cref="Confirm"/> une fois inscrit.</summary>
    public ArchiveChanges Changes(DateTimeOffset now)
    {
        lock (_lock)
        {
            return new(
                [.. _files.Values.OrderBy(f => f.Start)],
                [
                    .. _gaps.Values
                        .Where(g => g.Id != _undatedFallback
                            && (g.End is not null || now - g.Start >= _announceAfter))
                        .OrderBy(g => g.Start),
                ]);
        }
    }

    public void Confirm(ArchiveChanges changes)
    {
        lock (_lock)
        {
            foreach (var file in changes.Files.Where(f => f.Sha256 is not null))
            {
                _files.Remove(file.Id);
            }

            foreach (var gap in changes.Gaps.Where(g => g.End is not null))
            {
                _gaps.Remove(gap.Id);
            }
        }
    }

    public void Dispose()
    {
        _file?.Dispose();
        _hash?.Dispose();
    }

    private void Wait(ReadOnlySpan<byte> frame, Mp3Header header, DateTimeOffset now)
    {
        if (_waiting.Count == 0)
        {
            _firstArrival = now;
            _estimate = DateTimeOffset.MaxValue;
        }

        _waiting.Add(frame.ToArray());
        _waitingSamples += header.Samples;

        // Une trame n'arrive jamais avant d'avoir été diffusée : la plus en avance donne l'heure vraie.
        var start = now - Duration(_waitingSamples);
        _estimate = start < _estimate ? start : _estimate;
        if (now - _firstArrival >= options.Value.Settle)
        {
            Commit(now);
        }
    }

    private void Commit(DateTimeOffset now)
    {
        if (_waiting.Count == 0)
        {
            return;
        }

        // Toutes les trames d'une même fréquence ont le même nombre d'échantillons.
        var perFrame = _waitingSamples / _waiting.Count;
        var skipped = 0;
        if (_end is { } end && end - _estimate > ArchiveRules.Tolerance && end - _estimate < _maxOverlap)
        {
            // L'avance d'Icecast répète ce qui est déjà écrit.
            skipped = (int)Math.Min(_waiting.Count, (end - _estimate) / Duration(perFrame));
        }

        var start = Truncate(_estimate + Duration(skipped * perFrame));
        var frames = _waiting.Skip(skipped).ToList();
        ClearWaiting();
        if (frames.Count == 0 || !CheckSpace(now))
        {
            _undatedFallback = null;
            return;
        }

        _file = new(
            storage.PathOf(start), FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
        _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        _current = new(Guid.CreateVersion7(), start, TimeSpan.Zero, null);
        _samples = 0;
        _isBroken = false;
        _cutAt = ArchiveRules.CutAfter(start);
        foreach (var frame in frames)
        {
            Write(frame, Mp3Header.Read(frame)!.Value);
        }

        _file.Flush();
        _flushedAt = now;
        EndMissing(start);
        _end = _current.Start + _current.Duration;
        if (_undatedFallback is { } id)
        {
            // Titre vide dès la connexion : l'avance déjà reçue est aussi du repli.
            var gap = _gaps[id];
            var dated = _gaps[id] = gap with { Start = start, End = gap.End < start ? start : gap.End };
            _fallback = _fallback?.Id == id ? dated : _fallback;
            _undatedFallback = null;
        }
    }

    private void Write(ReadOnlySpan<byte> frame, Mp3Header header)
    {
        try
        {
            _file!.Write(frame);
        }
        catch (IOException)
        {
            _isBroken = true;
            throw;
        }

        _hash!.AppendData(frame);
        _samples += header.Samples;
        _current = _files[_current!.Id] = _current with { Duration = Duration(_samples) };
    }

    private void Close(DateTimeOffset now)
    {
        if (_file is null)
        {
            Commit(now); // Coupure avant la fin de l'attente : ce qui est reçu est gardé.
        }

        ClearWaiting();
        if (_file is null)
        {
            return;
        }

        var current = _current!;
        var hash = Convert.ToHexStringLower(_hash!.GetHashAndReset());
        _hash.Dispose();
        var file = _file;
        _file = null;
        _hash = null;
        _current = null;
        _end = current.Start + current.Duration;
        try
        {
            file.Dispose();
        }
        catch (IOException)
        {
            _isBroken = true;
        }

        // Écriture incomplète : sans empreinte, le fichier sera mesuré de nouveau au prochain démarrage.
        _files[current.Id] = current with { Sha256 = _isBroken ? null : hash };
    }

    private bool CheckSpace(DateTimeOffset now)
    {
        _spaceAt = now;
        if (storage.Space().Free >= options.Value.MinFreeBytes)
        {
            return true;
        }

        if (_file is not null)
        {
            Close(now);
        }

        OpenMissing(ArchiveGapCause.Disk);
        return false;
    }

    private void OpenMissing(string cause)
    {
        if (_missing is null)
        {
            _missing = new(Guid.CreateVersion7(), Truncate(_end!.Value), null, cause);
        }
        else if (cause is ArchiveGapCause.Disk or ArchiveGapCause.Format)
        {
            _missing = _missing with { Cause = cause };
        }

        _gaps[_missing.Id] = _missing;
    }

    private void EndMissing(DateTimeOffset start)
    {
        if (_missing is null && _end is { } end && start - end > ArchiveRules.Tolerance)
        {
            OpenMissing(ArchiveGapCause.Stream);
        }

        if (_missing is { } gap)
        {
            _gaps[gap.Id] = gap with
            {
                End = start - gap.Start > ArchiveRules.Tolerance ? start : gap.Start,
            };
            _missing = null;
        }
    }

    private void EndFallback(DateTimeOffset end)
    {
        if (_fallback is { } fallback)
        {
            _gaps[fallback.Id] = fallback with { End = end > fallback.Start ? Truncate(end) : fallback.Start };
            _fallback = null;
        }
    }

    private void ClearWaiting()
    {
        _waiting.Clear();
        _waitingSamples = 0;
    }

    private TimeSpan Duration(long samples) => TimeSpan.FromTicks(samples * TimeSpan.TicksPerSecond / _rate);

    /// <summary>À la milliseconde, comme le nom du fichier.</summary>
    private static DateTimeOffset Truncate(DateTimeOffset instant) =>
        new(instant.UtcTicks - (instant.UtcTicks % TimeSpan.TicksPerMillisecond), TimeSpan.Zero);
}
