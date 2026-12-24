using AzuraPortail.Core.Playout;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AzuraPortail.Infrastructure.Playout;

/// <summary>
/// Une seule modification du plan à la fois : publication, envoi au plugin et jugement s'attendent. Verrou sur
/// la ligne <c>playout_state</c>, tenu jusqu'à la fin de la transaction.
/// </summary>
internal sealed class PlayoutLock : IAsyncDisposable
{
    private readonly PortalDbContext _db;
    private readonly IDbContextTransaction? _transaction;

    private PlayoutLock(PortalDbContext db, IDbContextTransaction? transaction, PlayoutState state)
    {
        _db = db;
        _transaction = transaction;
        State = state;
    }

    public PlayoutState State { get; }

    public static async Task<PlayoutLock> TakeAsync(
        PortalDbContext db,
        Guid stationId,
        CancellationToken cancellationToken)
    {
        var transaction = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(cancellationToken)
            : null;
        try
        {
            await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO playout_state (id, station_id, revision, has_changes, created_at, updated_at)
                VALUES ({Guid.CreateVersion7()}, {stationId}, 0, false, now(), now())
                ON CONFLICT (station_id) DO NOTHING
                """,
                cancellationToken);
            var state = await db.PlayoutStates
                .FromSql($"SELECT * FROM playout_state WHERE station_id = {stationId} FOR UPDATE")
                .SingleAsync(cancellationToken);
            await db.Entry(state).ReloadAsync(cancellationToken); // Déjà suivie : ses valeurs dateraient d'avant le verrou.
            return new PlayoutLock(db, transaction, state);
        }
        catch
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }

            throw;
        }
    }

    public async Task CommitAsync(CancellationToken cancellationToken)
    {
        await _db.SaveChangesAsync(cancellationToken);
        if (_transaction is not null)
        {
            await _transaction.CommitAsync(cancellationToken);
        }
    }

    /// <summary>
    /// Enregistre et demande un envoi. Les changements faits avant l'envoi suivant n'en demandent qu'un. Chaque
    /// changement a sa révision : le studio qui l'annonce a forcément reçu ce contenu.
    /// </summary>
    public async Task CommitChangedAsync(JobQueue queue, CancellationToken cancellationToken)
    {
        State.Revision++;
        if (!State.HasChanges)
        {
            State.HasChanges = true;
            await queue.EnqueueAsync(
                PlanPusher.Type,
                new { },
                State.StationId,
                dedupKey: FormattableString.Invariant($"{PlanPusher.Type}:{State.StationId}:{State.Revision}"),
                maxAttempts: 1,
                cancellationToken: cancellationToken);
        }

        await CommitAsync(cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_transaction is not null)
        {
            await _transaction.DisposeAsync();
        }
    }
}
