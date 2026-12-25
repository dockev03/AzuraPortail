using AzuraPortail.Infrastructure.Archive;

namespace AzuraPortail.Worker;

/// <summary>Tient l'enregistreur en marche. À part de la file de travaux : il doit survivre à une base en panne.</summary>
public sealed partial class ArchiveWorker(ArchiveRecorder recorder, ILogger<ArchiveWorker> logger) : BackgroundService
{
    private static readonly TimeSpan _retry = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await recorder.RunAsync(stoppingToken);
                return;
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                LogRecorderFailed(exception);
                await Task.Delay(_retry, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    [LoggerMessage(LogLevel.Error, "Archive : enregistreur arrêté par une erreur, nouvel essai.")]
    private partial void LogRecorderFailed(Exception exception);
}
