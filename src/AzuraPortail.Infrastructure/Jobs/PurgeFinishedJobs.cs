namespace AzuraPortail.Infrastructure.Jobs;

/// <summary>Efface chaque nuit les travaux terminés depuis plus de 7 jours.</summary>
public sealed class PurgeFinishedJobs(JobQueue queue, TimeProvider timeProvider) : IJobHandler
{
    public const string Type = "jobs.purge";

    public static readonly TimeOnly Time = new(3, 40);

    private static readonly TimeSpan _retention = TimeSpan.FromDays(7);

    public Task HandleAsync(Job job, CancellationToken cancellationToken) =>
        queue.PurgeFinishedAsync(timeProvider.GetUtcNow() - _retention, cancellationToken);
}
