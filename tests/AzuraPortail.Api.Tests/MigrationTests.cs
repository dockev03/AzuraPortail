using AzuraPortail.Core;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Api.Tests;

public sealed class MigrationTests
{
    [Fact]
    public async Task Migrations_apply_to_an_empty_database_and_stamp_dates_in_utc()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var database = $"test_{Guid.NewGuid():N}";
        await using var factory = new PortalFactory($"{PortalFactory.ServerConnectionString};Database={database}");
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();

        try
        {
            await db.Database.MigrateAsync(cancellationToken);
            var station = new Station { Name = "Test", TimeZone = "Europe/Paris", Language = "fr" };
            db.Stations.Add(station);
            await db.SaveChangesAsync(cancellationToken);
            db.ChangeTracker.Clear();

            var saved = await db.Stations.SingleAsync(cancellationToken);

            Assert.Equal(7, saved.Id.Version);
            Assert.Equal(TimeSpan.Zero, saved.CreatedAt.Offset);
            Assert.NotEqual(default, saved.CreatedAt);
            Assert.False(db.Database.HasPendingModelChanges());
        }
        finally
        {
            await db.Database.EnsureDeletedAsync(CancellationToken.None);
        }
    }
}
