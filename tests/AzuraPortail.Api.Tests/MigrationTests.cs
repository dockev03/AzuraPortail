using AzuraPortail.Core;
using AzuraPortail.Infrastructure.Audio;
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

    [Fact]
    public async Task Sounds_from_before_the_correction_are_measured_again()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new PortalFactory(
            $"{PortalFactory.ServerConnectionString};Database=test_{Guid.NewGuid():N}");
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();

        try
        {
            await db.Database.MigrateAsync("AddSoundsAndSheets", cancellationToken);
            await db.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO station (id, name, time_zone, language, created_at, updated_at)
                VALUES ('00000000-0000-0000-0000-000000000001', 'Test', 'Europe/Paris', 'fr', now(), now());
                INSERT INTO app_user (id, station_id, email, name, is_active, created_at, updated_at)
                VALUES ('00000000-0000-0000-0000-000000000002', '00000000-0000-0000-0000-000000000001',
                        'a@example.test', 'A', true, now(), now());
                INSERT INTO audio_asset (id, station_id, owner_id, kind, title, status, created_at, updated_at)
                SELECT id::uuid, '00000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-000000000002',
                       'segment', status, status, now(), now()
                FROM (VALUES ('00000000-0000-0000-0000-000000000003', 'ready'),
                             ('00000000-0000-0000-0000-000000000004', 'rejected')) AS sound (id, status);
                INSERT INTO audio_version (id, asset_id, number, origin, file_id, original_name, size_bytes,
                                           created_at, updated_at)
                SELECT gen_random_uuid(), id, 1, 'upload', gen_random_uuid(), 'a.mp3', 1, now(), now()
                FROM audio_asset;
                """,
                cancellationToken);

            await db.Database.MigrateAsync(cancellationToken);

            var statuses = await db.AudioAssets.ToDictionaryAsync(a => a.Title, a => a.Status, cancellationToken);
            Assert.Equal("processing", statuses["ready"]);
            Assert.Equal("rejected", statuses["rejected"]);
            var version = await db.AudioVersions
                .Where(v => db.AudioAssets.Any(a => a.Id == v.AssetId && a.Title == "ready"))
                .SingleAsync(cancellationToken);
            var job = await db.Jobs.SingleAsync(j => j.Type == AnalyzeAudio.Type, cancellationToken);
            Assert.Equal(version.Id, job.ReadPayload<AnalyzeAudioPayload>().VersionId);
        }
        finally
        {
            await db.Database.EnsureDeletedAsync(CancellationToken.None);
        }
    }
}
