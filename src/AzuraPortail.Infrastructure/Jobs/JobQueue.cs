using System.Text.Json;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Jobs;

/// <summary>File de travaux dans PostgreSQL. Tous les changements d'état passent par ici.</summary>
public sealed class JobQueue(PortalDbContext db, TimeProvider timeProvider, JobOptions options)
{
    public const int DefaultMaxAttempts = 5;

    private const string EmptyPayload = "{}";

    private const int MaxErrorLength = 2000;

    /// <summary>
    /// Ajoute un travail. Écrit tout de suite, dans la transaction en cours s'il y en a une.
    /// Renvoie false si la clé anti-doublon est déjà prise.
    /// </summary>
    public async Task<bool> EnqueueAsync<TPayload>(
        string type,
        TPayload payload,
        Guid? stationId = null,
        DateTimeOffset? runAt = null,
        string? dedupKey = null,
        int maxAttempts = DefaultMaxAttempts,
        CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow();
        var json = JsonSerializer.Serialize(payload, JsonSerializerOptions.Web);
        var due = (runAt ?? now).ToUniversalTime();
        var inserted = await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO job (id, station_id, type, payload, status, run_at, attempts, max_attempts,
                             dedup_key, created_at, updated_at)
            VALUES ({Guid.CreateVersion7()}, {stationId}::uuid, {type}, {json}::jsonb, {JobStatus.Pending},
                    {due}, 0, {maxAttempts}, {dedupKey}::text, {now}, {now})
            ON CONFLICT (dedup_key) DO NOTHING
            """,
            cancellationToken);
        return inserted == 1;
    }

    /// <summary>
    /// Ajoute un passage de tâche périodique, sauf s'il existe déjà ou si le précédent n'est pas fini.
    /// </summary>
    public async Task<bool> EnqueuePeriodicAsync(
        string type,
        DateTimeOffset slot,
        int maxAttempts,
        Guid? stationId,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var due = slot.ToUniversalTime();
        var dedupKey = FormattableString.Invariant($"{type}@{due:yyyyMMdd'T'HHmmss'Z'}");
        var inserted = await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO job (id, station_id, type, payload, status, run_at, attempts, max_attempts,
                             dedup_key, created_at, updated_at)
            SELECT {Guid.CreateVersion7()}::uuid, {stationId}::uuid, {type}::text, {EmptyPayload}::jsonb,
                   {JobStatus.Pending}::text, {due}::timestamptz, 0, {maxAttempts}::int, {dedupKey}::text,
                   {now}::timestamptz, {now}::timestamptz
            WHERE NOT EXISTS (
                SELECT 1 FROM job WHERE type = {type} AND status IN ('pending', 'running'))
            ON CONFLICT (dedup_key) DO NOTHING
            """,
            cancellationToken);
        return inserted == 1;
    }

    /// <summary>Prend le travail dû le plus ancien, y compris celui d'un worker disparu.</summary>
    public async Task<Job?> ClaimAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var claimed = await db.Jobs.FromSql(
            $"""
            WITH next AS MATERIALIZED (
                SELECT id FROM job
                WHERE attempts < max_attempts
                  AND ((status = 'pending' AND run_at <= {now})
                    OR (status = 'running' AND leased_until <= {now}))
                ORDER BY run_at, id
                LIMIT 1
                FOR UPDATE SKIP LOCKED)
            UPDATE job SET status = 'running', attempts = job.attempts + 1, lease_id = {Guid.NewGuid()},
                           leased_until = {now + options.LeaseDuration}, updated_at = {now}
            FROM next WHERE job.id = next.id
            RETURNING job.*
            """)
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        return claimed.SingleOrDefault();
    }

    /// <summary>Prolonge le bail. False : le travail appartient désormais à un autre worker.</summary>
    public async Task<bool> RenewAsync(Job job, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        return await Held(job).ExecuteUpdateAsync(
            set => set
                .SetProperty(j => j.LeasedUntil, now + options.LeaseDuration)
                .SetProperty(j => j.UpdatedAt, now),
            cancellationToken) == 1;
    }

    public async Task<bool> CompleteAsync(Job job, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        return await Held(job).ExecuteUpdateAsync(
            set => set
                .SetProperty(j => j.Status, JobStatus.Done)
                .SetProperty(j => j.FinishedAt, now)
                .SetProperty(j => j.LeaseId, (Guid?)null)
                .SetProperty(j => j.LeasedUntil, (DateTimeOffset?)null)
                .SetProperty(j => j.LastError, (string?)null)
                .SetProperty(j => j.UpdatedAt, now),
            cancellationToken) == 1;
    }

    /// <summary>Remet en file avec un délai croissant, ou marque en échec après la dernière tentative.</summary>
    public async Task<bool> FailAsync(Job job, string error, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var isLast = job.Attempts >= job.MaxAttempts;
        var status = isLast ? JobStatus.Failed : JobStatus.Pending;
        var runAt = isLast ? job.RunAt : now + RetryDelay(job.Attempts);
        DateTimeOffset? finishedAt = isLast ? now : null;
        var storedError = Clean(error);
        return await Held(job).ExecuteUpdateAsync(
            set => set
                .SetProperty(j => j.Status, status)
                .SetProperty(j => j.RunAt, runAt)
                .SetProperty(j => j.FinishedAt, finishedAt)
                .SetProperty(j => j.LeaseId, (Guid?)null)
                .SetProperty(j => j.LeasedUntil, (DateTimeOffset?)null)
                .SetProperty(j => j.LastError, storedError)
                .SetProperty(j => j.UpdatedAt, now),
            cancellationToken) == 1;
    }

    /// <summary>Arrêt propre du worker : rend le travail sans compter la tentative.</summary>
    public async Task<bool> ReleaseAsync(Job job, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        return await Held(job).ExecuteUpdateAsync(
            set => set
                .SetProperty(j => j.Status, JobStatus.Pending)
                .SetProperty(j => j.Attempts, j => j.Attempts - 1)
                .SetProperty(j => j.LeaseId, (Guid?)null)
                .SetProperty(j => j.LeasedUntil, (DateTimeOffset?)null)
                .SetProperty(j => j.UpdatedAt, now),
            cancellationToken) == 1;
    }

    /// <summary>Marque en échec les travaux dont le worker a disparu à la dernière tentative.</summary>
    public Task<int> FailAbandonedAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        return db.Jobs
            .Where(j => j.Status == JobStatus.Running && j.LeasedUntil <= now && j.Attempts >= j.MaxAttempts)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(j => j.Status, JobStatus.Failed)
                    .SetProperty(j => j.FinishedAt, now)
                    .SetProperty(j => j.LeaseId, (Guid?)null)
                    .SetProperty(j => j.LeasedUntil, (DateTimeOffset?)null)
                    .SetProperty(j => j.LastError, "Worker disparu pendant la dernière tentative.")
                    .SetProperty(j => j.UpdatedAt, now),
                cancellationToken);
    }

    public Task<int> PurgeFinishedAsync(DateTimeOffset before, CancellationToken cancellationToken) =>
        db.Jobs
            .Where(j => (j.Status == JobStatus.Done || j.Status == JobStatus.Failed) && j.FinishedAt < before)
            .ExecuteDeleteAsync(cancellationToken);

    /// <summary>30 s, 2 min, 8 min, 32 min, puis 1 h.</summary>
    public static TimeSpan RetryDelay(int attempts) =>
        TimeSpan.FromSeconds(Math.Min(30 * Math.Pow(4, attempts - 1), 3600));

    private IQueryable<Job> Held(Job job) =>
        db.Jobs.Where(j => j.Id == job.Id && j.LeaseId == job.LeaseId && j.Status == JobStatus.Running);

    // PostgreSQL refuse le caractère nul dans un texte.
    private static string Clean(string error)
    {
        var text = error.Replace("\0", string.Empty, StringComparison.Ordinal);
        return text.Length <= MaxErrorLength ? text : text[..MaxErrorLength];
    }
}
