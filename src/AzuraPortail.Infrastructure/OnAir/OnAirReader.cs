using AzuraPortail.Infrastructure.AzuraCast;

namespace AzuraPortail.Infrastructure.OnAir;

/// <param name="Value">Dernière réponse reçue, nulle tant qu'aucune n'est arrivée.</param>
/// <param name="ReadAt">Heure de cette réponse.</param>
/// <param name="Error">Code du dernier essai s'il a échoué.</param>
public sealed record Reading<T>(T? Value, DateTimeOffset? ReadAt, string? Error)
    where T : class;

/// <summary>Dernière réponse d'une source, relue au plus toutes les 10 s quel que soit le nombre d'écrans.</summary>
public sealed class CachedSource<T>(TimeProvider time) : IDisposable
    where T : class
{
    public static readonly TimeSpan RefreshAfter = TimeSpan.FromSeconds(10);

    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private Reading<T> _last = new(null, null, null);
    private DateTimeOffset _triedAt = DateTimeOffset.MinValue;

    public async Task<Reading<T>> GetAsync(
        Func<CancellationToken, Task<T>> read, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (time.GetUtcNow() - _triedAt < RefreshAfter)
            {
                return _last;
            }

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(Timeout);
            try
            {
                _last = new(await read(limit.Token), time.GetUtcNow(), null);
            }
            catch (AzuraCastException exception)
            {
                _last = _last with { Error = exception.Code };
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                _last = _last with { Error = AzuraCastErrors.Timeout };
            }

            _triedAt = time.GetUtcNow();
            return _last;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();
}

/// <summary>Ce que la vue « à l'antenne » lit à distance, gardé en mémoire : rien n'est écrit en base.</summary>
public sealed class OnAirCache(TimeProvider time) : IDisposable
{
    public CachedSource<NowPlaying> NowPlaying { get; } = new(time);

    public CachedSource<PluginQueue> Queue { get; } = new(time);

    public CachedSource<PluginHealth> Plugin { get; } = new(time);

    public void Dispose()
    {
        NowPlaying.Dispose();
        Queue.Dispose();
        Plugin.Dispose();
    }
}
