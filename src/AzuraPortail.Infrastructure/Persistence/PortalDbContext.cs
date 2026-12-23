using AzuraPortail.Core;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Persistence;

public sealed class PortalDbContext(DbContextOptions<PortalDbContext> options, TimeProvider timeProvider)
    : DbContext(options)
{
    public DbSet<Station> Stations => Set<Station>();

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampEntities();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        StampEntities();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Station>(station =>
        {
            station.ToTable("station");
            station.Property(s => s.Name).HasMaxLength(200);
            station.Property(s => s.Slogan).HasMaxLength(300);
            station.Property(s => s.TimeZone).HasMaxLength(64);
            station.Property(s => s.Language).HasMaxLength(16);
            station.HasQueryFilter(s => s.DeletedAt == null);
        });
    }

    private void StampEntities()
    {
        var now = timeProvider.GetUtcNow();
        foreach (var entry in ChangeTracker.Entries<Entity>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedAt = now;
                entry.Entity.UpdatedAt = now;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedAt = now;
            }
        }
    }
}
