using AzuraPortail.Infrastructure.Jobs;

namespace AzuraPortail.Worker;

/// <summary>Boucles du worker : planification des tâches périodiques et exécution des travaux.</summary>
public sealed partial class JobWorker(
    IServiceScopeFactory scopes,
    JobRunner runner,
    JobOptions options,
    TimeProvider timeProvider,
    ILogger<JobWorker> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(
        Enumerable.Range(0, options.Concurrency)
            .Select(_ => LoopAsync(RunOneAsync, stoppingToken))
            .Append(LoopAsync(ScheduleAsync, stoppingToken)));

    private async Task<TimeSpan> RunOneAsync(CancellationToken stoppingToken) =>
        await runner.RunNextAsync(stoppingToken) ? TimeSpan.Zero : options.PollInterval;

    private async Task<TimeSpan> ScheduleAsync(CancellationToken stoppingToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<PeriodicJobScheduler>().EnqueueDueAsync(stoppingToken);
        return options.ScheduleInterval;
    }

    /// <summary>Répète l'étape avec l'attente qu'elle demande. Une erreur ralentit la boucle, sans l'arrêter.</summary>
    private async Task LoopAsync(Func<CancellationToken, Task<TimeSpan>> step, CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var delay = await step(stoppingToken);
                await Task.Delay(delay, timeProvider, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                LogLoopError(exception, options.ErrorDelay);
                await Task.Delay(options.ErrorDelay, timeProvider, stoppingToken)
                    .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    [LoggerMessage(LogLevel.Error, "File de travaux indisponible, nouvel essai dans {Delay}.")]
    private partial void LogLoopError(Exception exception, TimeSpan delay);
}
