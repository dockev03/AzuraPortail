using System.Globalization;
using AzuraPortail.Core.Archive;
using AzuraPortail.Infrastructure.AzuraCast;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AzuraPortail.Infrastructure.Archive;

/// <summary>
/// Enregistre le flux public en continu, H24 et direct (ADR-10). L'écoute et l'inscription en base sont deux
/// boucles séparées : une base en panne ne coûte pas une seconde d'archive.
/// </summary>
public sealed partial class ArchiveRecorder(
    IServiceScopeFactory scopes,
    IHttpClientFactory clients,
    ArchiveStorage storage,
    IOptions<ArchiveOptions> options,
    IOptions<AzuraCastOptions> azuraCast,
    TimeProvider timeProvider,
    ILogger<ArchiveRecorder> logger)
{
    public const string ClientName = "archive";

    /// <summary>Sans son depuis ce délai : le trou commence, mais la connexion est gardée.</summary>
    private static readonly TimeSpan _silence = TimeSpan.FromSeconds(2);

    /// <summary>Sans son depuis ce délai : nouvelle connexion.</summary>
    private static readonly TimeSpan _hangUp = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan _connectTimeout = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan _saveInterval = TimeSpan.FromSeconds(5);

    /// <summary>Une coupure courte se rattrape à la seconde ; au-delà de trente essais, le rythme ralentit.</summary>
    private const int QuickRetries = 30;

    private string? _lastUrl;

    public async Task RunAsync(CancellationToken stoppingToken)
    {
        if (options.Value.StreamUrl is null or "" && azuraCast.Value.BaseUrl is null or "")
        {
            LogNotConfigured();
            return;
        }

        using var held = await LockAsync(stoppingToken);
        if (held is null)
        {
            return;
        }

        using var writer = new ArchiveWriter(storage, options);
        var startedAt = timeProvider.GetUtcNow();
        var existing = storage.Starts();
        writer.Resume(await LastEndAsync(existing, startedAt, stoppingToken), startedAt);

        var saving = SaveLoopAsync(writer, existing, stoppingToken);
        await ListenLoopAsync(writer, stoppingToken);
        await saving;

        // Arrêt normal : le dernier fichier est fermé et inscrit tout de suite.
        writer.Lose(timeProvider.GetUtcNow(), ArchiveGapCause.Stopped);
        using var limit = new CancellationTokenSource(_saveInterval);
        try
        {
            await SaveAsync(writer, limit.Token);
        }
        catch (Exception exception)
        {
            LogSaveError(exception); // Le prochain démarrage recale la base d'après les fichiers.
        }
    }

    private async Task<FileStream?> LockAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (storage.TryLock() is { } held)
                {
                    return held;
                }

                LogAlreadyRunning();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                LogStorageError(exception);
            }

            await PauseAsync(TimeSpan.FromSeconds(10), stoppingToken);
        }

        return null;
    }

    private async Task<DateTimeOffset?> LastEndAsync(
        IReadOnlyList<DateTimeOffset> existing, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // Un fichier daté du futur vient d'une horloge déréglée : il ne dit rien du dernier arrêt.
        var last = existing.Where(s => s < now).Select(s => (DateTimeOffset?)s).LastOrDefault();
        if (last is not { } start)
        {
            return null;
        }

        var (duration, _) = await ArchiveFile.MeasureAsync(storage.PathOf(start), cancellationToken);
        var end = start + duration;
        return end < now ? end : now;
    }

    private async Task ListenLoopAsync(ArchiveWriter writer, CancellationToken stoppingToken)
    {
        var failures = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            var cause = ArchiveGapCause.Stream;
            var heard = false;
            try
            {
                heard = await ListenAsync(writer, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (UnsupportedStreamException exception)
            {
                cause = ArchiveGapCause.Format;
                LogUnsupported(exception.ContentType);
            }
            catch (Exception exception) when (exception is HttpRequestException or AzuraCastException
                or OperationCanceledException)
            {
                LogStreamLost(exception.GetType().Name);
            }
            catch (Exception exception)
            {
                // Écriture impossible, ou imprévu : jamais de quoi arrêter l'enregistreur pour de bon.
                cause = exception is IOException or UnauthorizedAccessException ? ArchiveGapCause.Disk : cause;
                LogStorageError(exception);
            }

            failures = heard ? 0 : failures + 1;
            writer.Lose(timeProvider.GetUtcNow(), cause);
            await PauseAsync(TimeSpan.FromSeconds(failures <= QuickRetries ? 1 : 5), stoppingToken);
        }
    }

    /// <summary>Écoute jusqu'à la coupure. Vrai si du son est arrivé.</summary>
    private async Task<bool> ListenAsync(ArchiveWriter writer, CancellationToken stoppingToken)
    {
        using var client = clients.CreateClient(ClientName);
        using var request = new HttpRequestMessage(HttpMethod.Get, await UrlAsync(stoppingToken));
        request.Headers.Add("Icy-MetaData", "1");
        using var connecting = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        connecting.CancelAfter(_connectTimeout);
        using var response = await client.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, connecting.Token);
        response.EnsureSuccessStatusCode();
        var type = response.Content.Headers.ContentType?.MediaType;
        if (type is not ("audio/mpeg" or "audio/mp3"))
        {
            throw new UnsupportedStreamException(type);
        }

        await using var stream = await response.Content.ReadAsStreamAsync(connecting.Token);
        connecting.CancelAfter(Timeout.InfiniteTimeSpan);
        var icy = new IcyDemuxer(Interval(response));
        var splitter = new Mp3Splitter();
        var buffer = new byte[16 * 1024];
        var heard = false;
        while (true)
        {
            // Annuler une lecture fermerait la connexion : on attend la même lecture plus longtemps.
            var reading = stream.ReadAsync(buffer, stoppingToken).AsTask();
            if (!await ArrivesAsync(reading, _silence, stoppingToken))
            {
                writer.Lose(timeProvider.GetUtcNow(), ArchiveGapCause.Stream);
                if (!await ArrivesAsync(reading, _hangUp - _silence, stoppingToken))
                {
                    Forget(reading);
                    return heard;
                }
            }

            int read;
            try
            {
                read = await reading;
            }
            catch (IOException exception)
            {
                LogStreamLost(exception.GetType().Name); // À ne pas confondre avec une écriture impossible.
                return heard;
            }

            if (read == 0)
            {
                return heard;
            }

            var now = timeProvider.GetUtcNow();
            icy.Push(buffer.AsSpan(0, read), audio => splitter.Push(audio, (frame, header) =>
            {
                heard = true;
                writer.Add(frame, header, now);
            }));
            if (icy.TitleIsEmpty is { } isEmpty)
            {
                writer.SetFallback(isEmpty, now);
            }
        }
    }

    private static int Interval(HttpResponseMessage response) =>
        response.Headers.TryGetValues("icy-metaint", out var values)
        && int.TryParse(values.First(), NumberStyles.None, CultureInfo.InvariantCulture, out var interval)
            ? interval
            : 0;

    private static async Task<bool> ArrivesAsync(Task reading, TimeSpan delay, CancellationToken stoppingToken)
    {
        if (reading.IsCompleted)
        {
            return true;
        }

        using var timer = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var won = await Task.WhenAny(reading, Task.Delay(delay, timer.Token));
        await timer.CancelAsync();
        stoppingToken.ThrowIfCancellationRequested();
        return won == reading;
    }

    /// <summary>La lecture abandonnée échoue quand la connexion se ferme : son erreur est attendue.</summary>
    private static void Forget(Task task) =>
        task.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);

    private async Task<Uri> UrlAsync(CancellationToken cancellationToken)
    {
        var url = options.Value.StreamUrl;
        if (url is null or "")
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var playing = await scope.ServiceProvider.GetRequiredService<IAzuraCastClient>()
                    .GetNowPlayingAsync(cancellationToken);
                _lastUrl = playing.Station?.ListenUrl ?? _lastUrl;
            }
            catch (AzuraCastException) when (_lastUrl is not null)
            {
                // L'API peut être en panne et le flux marcher encore.
            }

            url = _lastUrl;
        }

        return Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
            ? uri!
            : throw new HttpRequestException("Adresse du flux absente ou invalide.");
    }

    private async Task SaveLoopAsync(
        ArchiveWriter writer, IReadOnlyList<DateTimeOffset> existing, CancellationToken stoppingToken)
    {
        var reconciled = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!reconciled)
                {
                    await using var scope = scopes.CreateAsyncScope();
                    reconciled = await scope.ServiceProvider.GetRequiredService<ArchiveCatalog>()
                        .ReconcileAsync(existing, stoppingToken);
                }

                if (reconciled)
                {
                    await SaveAsync(writer, stoppingToken);
                }
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                LogSaveError(exception);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            await PauseAsync(_saveInterval, stoppingToken);
        }
    }

    private async Task SaveAsync(ArchiveWriter writer, CancellationToken cancellationToken)
    {
        var changes = writer.Changes(timeProvider.GetUtcNow());
        await using var scope = scopes.CreateAsyncScope();
        if (await scope.ServiceProvider.GetRequiredService<ArchiveCatalog>().SaveAsync(changes, cancellationToken))
        {
            writer.Confirm(changes);
        }
    }

    private static async Task PauseAsync(TimeSpan delay, CancellationToken stoppingToken) =>
        await Task.Delay(delay, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

    private sealed class UnsupportedStreamException(string? contentType) : Exception
    {
        public string ContentType => contentType ?? "?";
    }

    [LoggerMessage(LogLevel.Warning, "Archive : ni flux ni AzuraCast configuré, rien n'est enregistré.")]
    private partial void LogNotConfigured();

    [LoggerMessage(LogLevel.Warning, "Archive : un autre enregistreur est déjà actif.")]
    private partial void LogAlreadyRunning();

    [LoggerMessage(LogLevel.Warning, "Archive : flux perdu ({Reason}), nouvel essai.")]
    private partial void LogStreamLost(string reason);

    [LoggerMessage(LogLevel.Error, "Archive : flux de type {ContentType}, seul le MP3 est enregistré.")]
    private partial void LogUnsupported(string contentType);

    [LoggerMessage(LogLevel.Error, "Archive : écriture impossible.")]
    private partial void LogStorageError(Exception exception);

    [LoggerMessage(LogLevel.Error, "Archive : base indisponible, l'enregistrement continue.")]
    private partial void LogSaveError(Exception exception);
}
