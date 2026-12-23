using AzuraPortail.Core;
using AzuraPortail.Infrastructure.Jobs;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Persistence;

public sealed class PortalDbContext(DbContextOptions<PortalDbContext> options, TimeProvider timeProvider)
    : DbContext(options)
{
    public DbSet<Station> Stations => Set<Station>();

    public DbSet<Job> Jobs => Set<Job>();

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

        modelBuilder.Entity<Job>(job =>
        {
            job.ToTable("job", table => table.HasCheckConstraint(
                "ck_job_status", "status IN ('pending', 'running', 'done', 'failed')"));
            job.Property(j => j.Type).HasMaxLength(100);
            job.Property(j => j.Payload).HasColumnType("jsonb");
            job.Property(j => j.Status).HasMaxLength(16);
            job.Property(j => j.DedupKey).HasMaxLength(200);
            job.HasOne<Station>().WithMany().HasForeignKey(j => j.StationId).OnDelete(DeleteBehavior.Restrict);
            job.HasIndex(j => j.DedupKey).IsUnique();
            job.HasIndex(j => j.RunAt).HasFilter("status IN ('pending', 'running')");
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
