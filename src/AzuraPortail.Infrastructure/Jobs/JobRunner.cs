using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AzuraPortail.Infrastructure.Jobs;

/// <summary>Prend un travail, l'exécute, prolonge son bail et enregistre le résultat.</summary>
public sealed partial class JobRunner(
    IServiceScopeFactory scopes,
    TimeProvider timeProvider,
    JobOptions options,
    ILogger<JobRunner> logger)
{
    /// <summary>Renvoie false si aucun travail n'est dû.</summary>
    public async Task<bool> RunNextAsync(CancellationToken stoppingToken)
    {
        var job = await WithQueueAsync(queue => queue.ClaimAsync(stoppingToken));
        if (job is null)
        {
            return false;
        }

        using var leaseLost = new CancellationTokenSource();
        using var finished = new CancellationTokenSource();
        using var handling = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, leaseLost.Token);
        var renewal = KeepLeaseAsync(job, leaseLost, finished.Token);

        Exception? error = null;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var handler = scope.ServiceProvider.GetKeyedService<IJobHandler>(job.Type)
                ?? throw new InvalidOperationException("Type de travail inconnu.");
            await handler.HandleAsync(job, handling.Token);
        }
        catch (Exception exception)
        {
            error = exception;
        }
        finally
        {
            await finished.CancelAsync();
            await renewal;
        }

        // Un délai dépassé dans le traitement lève aussi cette exception : seul l'arrêt du worker rend le travail.
        var isStopping = error is OperationCanceledException && stoppingToken.IsCancellationRequested;

        // Le résultat est enregistré même pendant l'arrêt du worker.
        var recorded = await WithQueueAsync(queue => error switch
        {
            null => queue.CompleteAsync(job, CancellationToken.None),
            _ when isStopping => queue.ReleaseAsync(job, CancellationToken.None),
            _ => queue.FailAsync(job, Redacted($"{error.GetType().Name}: {error.Message}"), CancellationToken.None),
        });

        if (!recorded)
        {
            LogLeaseLost(job.Id, job.Type);
        }
        else if (error is not null && !isStopping)
        {
            LogFailure(job.Id, job.Type, job.Attempts, job.MaxAttempts, Redacted(error.ToString()));
        }

        return true;
    }

    private async Task KeepLeaseAsync(Job job, CancellationTokenSource leaseLost, CancellationToken finished)
    {
        var leasedUntil = job.LeasedUntil;
        while (true)
        {
            try
            {
                await Task.Delay(options.LeaseRenewal, timeProvider, finished);
                var renewedAt = timeProvider.GetUtcNow();
                if (!await WithQueueAsync(queue => queue.RenewAsync(job, finished)))
                {
                    await leaseLost.CancelAsync();
                    return;
                }

                leasedUntil = renewedAt + options.LeaseDuration;
            }
            catch (OperationCanceledException) when (finished.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                LogRenewalError(exception, job.Id);
                if (timeProvider.GetUtcNow() >= leasedUntil)
                {
                    // Un autre worker peut l'avoir repris : on s'arrête plutôt que de le jouer deux fois.
                    await leaseLost.CancelAsync();
                    return;
                }
            }
        }
    }

    private async Task<T> WithQueueAsync<T>(Func<JobQueue, Task<T>> action)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<JobQueue>());
    }

    /// <summary>Un message d'erreur, celui d'un serveur de messagerie surtout, peut citer une adresse.</summary>
    private static string Redacted(string text) => MailAddress().Replace(text, "[adresse]");

    [GeneratedRegex(@"[^\s<>""'()\[\],;:=]+@[^\s<>""'()\[\],;:=]+", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex MailAddress();

    [LoggerMessage(LogLevel.Error,
        "Travail {JobId} ({JobType}) en erreur, tentative {Attempt} sur {MaxAttempts}. {Detail}")]
    private partial void LogFailure(Guid jobId, string jobType, int attempt, int maxAttempts, string detail);

    [LoggerMessage(LogLevel.Warning, "Bail perdu pour le travail {JobId} ({JobType}), résultat ignoré.")]
    private partial void LogLeaseLost(Guid jobId, string jobType);

    [LoggerMessage(LogLevel.Warning, "Bail du travail {JobId} non prolongé, nouvel essai.")]
    private partial void LogRenewalError(Exception exception, Guid jobId);
}
