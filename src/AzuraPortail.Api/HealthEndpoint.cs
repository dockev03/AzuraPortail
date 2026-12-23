using AzuraPortail.Infrastructure.Persistence;

namespace AzuraPortail.Api;

public static class HealthEndpoint
{
    public static void MapHealth(this IEndpointRouteBuilder routes) =>
        routes.MapGet("/health", async (PortalDbContext db, CancellationToken cancellationToken) =>
            await db.Database.CanConnectAsync(cancellationToken)
                ? Results.Ok(new { status = "ok" })
                : Results.Problem(
                    statusCode: StatusCodes.Status503ServiceUnavailable,
                    extensions: new Dictionary<string, object?>
                    {
                        [ApiErrors.CodeKey] = ApiErrors.DatabaseUnavailable,
                    })).AllowAnonymous();
}
