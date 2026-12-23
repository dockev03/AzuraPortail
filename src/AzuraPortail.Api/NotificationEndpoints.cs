using AzuraPortail.Api.Accounts;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Notifications;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Api;

/// <summary>Chacun ne voit et ne modifie que les siennes.</summary>
public static class NotificationEndpoints
{
    public const int ListSize = 100;

    public sealed record NotificationView(
        Guid Id,
        DateTimeOffset CreatedAt,
        string Title,
        string Text,
        bool IsRead);

    public sealed record ListView(IReadOnlyList<NotificationView> Items, int Unread);

    public sealed record Preferences(bool EmailDigest);

    public static void MapNotifications(this IEndpointRouteBuilder routes)
    {
        var notifications = routes.MapGroup("/api/notifications").RequireActiveAccount();

        notifications.MapGet("", async (
            HttpContext context,
            PortalDbContext db,
            NotificationService service,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var userId = UserId(context);
            var mine = db.Notifications.AsNoTracking().Where(n => n.UserId == userId);
            var latest = await mine.OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id)
                .Take(ListSize)
                .ToListAsync(cancellationToken);
            // Dates rendues à l'heure de la station, pas à celle du navigateur.
            var timeZone = await db.Stations.Select(s => s.TimeZone).SingleAsync(cancellationToken);
            var clock = StationClock.TryCreate(timeZone, timeProvider)
                ?? throw new InvalidOperationException("Fuseau de la station inconnu.");
            var items = latest.Select(n =>
            {
                var content = service.Render(n);
                return new NotificationView(n.Id, clock.ToLocal(n.CreatedAt), content.Title, content.Text, n.ReadAt is not null);
            }).ToList();
            return new ListView(items, await mine.CountAsync(n => n.ReadAt == null, cancellationToken));
        });

        notifications.MapPost("/{id:guid}/read", async (
            Guid id,
            HttpContext context,
            PortalDbContext db,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var userId = UserId(context);
            var now = timeProvider.GetUtcNow();
            var found = await db.Notifications.Where(n => n.Id == id && n.UserId == userId).ExecuteUpdateAsync(
                set => set.SetProperty(n => n.ReadAt, n => n.ReadAt ?? now).SetProperty(n => n.UpdatedAt, now),
                cancellationToken);
            return found == 1
                ? Results.NoContent()
                : ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound);
        });

        notifications.MapPost("/read-all", async (
            HttpContext context,
            PortalDbContext db,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var userId = UserId(context);
            var now = timeProvider.GetUtcNow();
            await db.Notifications.Where(n => n.UserId == userId && n.ReadAt == null).ExecuteUpdateAsync(
                set => set.SetProperty(n => n.ReadAt, now).SetProperty(n => n.UpdatedAt, now),
                cancellationToken);
            return Results.NoContent();
        });

        notifications.MapGet("/preferences", async (
            HttpContext context,
            PortalDbContext db,
            CancellationToken cancellationToken) =>
        {
            var userId = UserId(context);
            return new Preferences(await db.Users.Where(u => u.Id == userId)
                .Select(u => u.EmailDigest)
                .SingleAsync(cancellationToken));
        });

        notifications.MapPut("/preferences", async (
            Preferences preferences,
            HttpContext context,
            PortalDbContext db,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var userId = UserId(context);
            var now = timeProvider.GetUtcNow();
            await db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(
                set => set.SetProperty(u => u.EmailDigest, preferences.EmailDigest).SetProperty(u => u.UpdatedAt, now),
                cancellationToken);
            return Results.NoContent();
        });
    }

    private static Guid UserId(HttpContext context) =>
        context.Features.GetRequiredFeature<SignedInUser>().UserId;
}
