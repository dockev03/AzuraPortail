using AzuraPortail.Core;
using AzuraPortail.Core.Archive;
using AzuraPortail.Core.Plays;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Plays;
using AzuraPortail.Infrastructure.Tests.AzuraCast;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests.Plays;

public sealed class ListenerSamplerTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_run_keeps_the_count_and_whether_the_stream_is_live()
    {
        await using var sim = new SimulatorHost();
        sim.Start();
        await using var host = await JobTestHost.StartAsync();
        await host.WithDbAsync(async db =>
        {
            db.Stations.Add(new Station { Name = "Radio", TimeZone = "Europe/Paris", Language = "fr" });
            await db.SaveChangesAsync(Token);
        });
        Task SampleAsync() => host.WithDbAsync(db => new ListenerSampler(db, sim.Native, sim.Time)
            .HandleAsync(new Job { Type = ListenerSampler.Type, Payload = "{}" }, Token));

        await SampleAsync();
        sim.Station.SetLive(true, "animateur");
        sim.Advance(30);
        await host.WithDbAsync(async db =>
        {
            db.ArchiveGaps.Add(new()
            {
                StationId = await db.Stations.Select(s => s.Id).SingleAsync(Token),
                StartedAt = sim.Time.GetUtcNow().AddSeconds(-20),
                Cause = ArchiveGapCause.Stream,
            });
            await db.SaveChangesAsync(Token);
        });
        await SampleAsync();
        sim.Failure.Status = 503;
        await SampleAsync(); // AzuraCast en panne : aucun relevé inventé, et le travail n’échoue pas.

        var samples = new List<ListenerSample>();
        await host.WithDbAsync(async db =>
            samples = await db.ListenerSamples.OrderBy(s => s.At).ToListAsync(Token));
        Assert.Equal([false, true], samples.Select(s => s.IsLive));
        Assert.All(samples, s => Assert.True(s.Listeners >= 0));
        Assert.Equal([true, false], samples.Select(s => s.IsRecorderListening));
    }
}
