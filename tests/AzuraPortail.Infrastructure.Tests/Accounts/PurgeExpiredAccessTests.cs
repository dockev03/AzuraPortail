using AzuraPortail.Core;
using AzuraPortail.Core.Accounts;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Jobs;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests.Accounts;

public sealed class PurgeExpiredAccessTests
{
    [Fact]
    public async Task Deletes_only_what_has_expired()
    {
        var token = TestContext.Current.CancellationToken;
        await using var host = await JobTestHost.StartAsync();
        var now = host.Time.Now;

        await host.WithDbAsync(async db =>
        {
            var station = new Station { Name = "Test", TimeZone = "Europe/Paris", Language = "fr" };
            var users = new[] { "a@example.test", "b@example.test" }
                .Select(email => new AppUser { StationId = station.Id, Email = email, Name = email })
                .ToArray();
            db.Add(station);
            db.AddRange(users);
            foreach (var (user, expiresAt) in users.Zip([now, now.AddMinutes(1)]))
            {
                var hash = SecretToken.Hash(SecretToken.Create());
                db.Sessions.Add(new UserSession
                {
                    StationId = station.Id,
                    UserId = user.Id,
                    TokenHash = hash,
                    ExpiresAt = expiresAt,
                });
                db.TrustedDevices.Add(new TrustedDevice
                {
                    StationId = station.Id,
                    UserId = user.Id,
                    TokenHash = hash,
                    Name = "Navigateur",
                    ExpiresAt = expiresAt,
                });
                db.Invitations.Add(new UserInvitation
                {
                    StationId = station.Id,
                    UserId = user.Id,
                    TokenHash = hash,
                    ExpiresAt = expiresAt,
                });
            }

            await db.SaveChangesAsync(token);

            await new PurgeExpiredAccess(db, host.Time).HandleAsync(
                new Job { Type = PurgeExpiredAccess.Type, Payload = "{}" }, token);

            Assert.True((await db.Sessions.AsNoTracking().SingleAsync(token)).ExpiresAt > now);
            Assert.True((await db.TrustedDevices.AsNoTracking().SingleAsync(token)).ExpiresAt > now);
            Assert.True((await db.Invitations.AsNoTracking().SingleAsync(token)).ExpiresAt > now);
        });
    }
}
