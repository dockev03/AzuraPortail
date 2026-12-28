using System.Net;
using AzuraPortail.Infrastructure.AzuraCast;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests.AzuraCast;

public sealed class NativeClientTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Now_playing_is_read()
    {
        await using var host = new SimulatorHost();
        host.Start();
        host.Advance(10);

        var now = await host.Native.GetNowPlayingAsync(Token);

        Assert.True(now.IsOnline);
        Assert.False(now.Live.IsLive);
        Assert.Equal(10, now.NowPlayingTrack!.Elapsed);
    }

    [Fact]
    public async Task A_station_key_does_not_open_the_administration()
    {
        await using var host = new SimulatorHost();

        Assert.False(await host.Native.HasAdminAccessAsync(Token));
    }

    [Theory]
    [InlineData(100)]
    [InlineData(1024)]
    [InlineData(2500)]
    public async Task Upload_in_chunks_returns_the_created_media(int size)
    {
        await using var host = new SimulatorHost(chunkBytes: 1024);
        await host.Native.CreateDirectoryAsync("", "portail", Token);
        await host.Native.CreateDirectoryAsync("portail", "chroniques", Token);

        using var content = new MemoryStream(new byte[size]);
        var media = await host.Native.UploadAsync("portail/chroniques", "meteo été.mp3", content, Token);

        Assert.Equal("portail/chroniques/meteo été.mp3", media.Path);
        // Une liste n'a pas d'égalité par valeur : elle est contrôlée à part.
        Assert.Empty(media.Playlists!);
        var expected = media with { Playlists = null };
        Assert.Equal(expected, await host.Native.GetFileAsync(media.Id, Token) with { Playlists = null });
        Assert.Contains(expected, (await host.Native.GetFilesAsync(Token)).Select(m => m with { Playlists = null }));
    }

    [Theory]
    [InlineData("musique", "a.mp3")]
    [InlineData("portail/../musique", "a.mp3")]
    [InlineData("portail", "../a.mp3")]
    [InlineData("portail", "a\\b.mp3")]
    public async Task Writing_outside_the_portal_directory_is_refused(string directory, string name)
    {
        await using var host = new SimulatorHost();
        using var content = new MemoryStream([1]);

        await Assert.ThrowsAsync<ArgumentException>(
            () => host.Native.UploadAsync(directory, name, content, Token));
    }

    [Fact]
    public async Task Unknown_file_is_reported()
    {
        await using var host = new SimulatorHost();

        var error = await Assert.ThrowsAsync<AzuraCastException>(() => host.Native.GetFileAsync(999, Token));

        Assert.Equal(AzuraCastErrors.NotFound, error.Code);
    }

    [Fact]
    public async Task Wrong_key_is_refused()
    {
        await using var host = new SimulatorHost(apiKey: "autre");

        var error = await Assert.ThrowsAsync<AzuraCastException>(() => host.Plugin.GetHealthAsync(Token));

        Assert.Equal(AzuraCastErrors.Unauthorized, error.Code);
        Assert.Equal(HttpStatusCode.Forbidden, error.Status);
    }

    [Fact]
    public async Task Missing_key_is_reported_without_any_call()
    {
        await using var host = new SimulatorHost(apiKey: null);

        var error = await Assert.ThrowsAsync<AzuraCastException>(() => host.Plugin.GetHealthAsync(Token));

        Assert.Equal(AzuraCastErrors.NotConfigured, error.Code);
    }

    [Fact]
    public async Task Server_failure_is_reported()
    {
        await using var host = new SimulatorHost();
        host.Failure.Status = 503;

        var error = await Assert.ThrowsAsync<AzuraCastException>(() => host.Native.GetNowPlayingAsync(Token));

        Assert.Equal(AzuraCastErrors.Rejected, error.Code);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, error.Status);
    }

    [Fact]
    public async Task Slow_server_gives_a_timeout()
    {
        await using var host = new SimulatorHost(timeout: TimeSpan.FromMilliseconds(200));
        host.Start();
        host.Failure.Delay = TimeSpan.FromSeconds(5);

        var error = await Assert.ThrowsAsync<AzuraCastException>(() => host.Native.GetNowPlayingAsync(Token));

        Assert.Equal(AzuraCastErrors.Timeout, error.Code);
    }
}
