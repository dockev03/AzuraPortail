using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Music;

/// <summary>
/// La synchronisation et les modifications du programmateur s'attendent : sans cela, une liste lue avant une
/// écriture de tags remettrait l'ancienne valeur. Verrou tenu jusqu'à la fin de la transaction en cours.
/// </summary>
internal static class LibraryLock
{
    private const long Key = 0x4D55_5331; // « MUS1 »

    public static Task TakeAsync(PortalDbContext db, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({Key})", cancellationToken);
}
