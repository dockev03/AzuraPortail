using AzuraPortail.Core.Supervision;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Api;

public static class HealthEndpoint
{
    public static void MapHealth(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/health", async (PortalDbContext db, CancellationToken cancellationToken) =>
            await db.Database.CanConnectAsync(cancellationToken)
                ? Healthy()
                : Unavailable(ApiErrors.DatabaseUnavailable)).AllowAnonymous();

        // À surveiller de l'extérieur : un portail dont les tâches sont arrêtées ne peut pas le dire (STU-07).
        routes.MapGet("/health/worker", async (
            PortalDbContext db, TimeProvider timeProvider, CancellationToken cancellationToken) =>
        {
            if (!await db.Database.CanConnectAsync(cancellationToken))
            {
                return Unavailable(ApiErrors.DatabaseUnavailable);
            }

            var since = timeProvider.GetUtcNow() - SupervisionRules.StoppedAfter;
            return await db.ComponentStates.AnyAsync(
                s => s.Component == Components.Portal && s.CheckedAt > since, cancellationToken)
                ? Healthy()
                : Unavailable(ApiErrors.WorkerStopped);
        }).AllowAnonymous();
    }

    private static IResult Healthy() => Results.Ok(new { status = "ok" });

    private static IResult Unavailable(string code) => Results.Problem(
        statusCode: StatusCodes.Status503ServiceUnavailable,
        extensions: new Dictionary<string, object?> { [ApiErrors.CodeKey] = code });
}
