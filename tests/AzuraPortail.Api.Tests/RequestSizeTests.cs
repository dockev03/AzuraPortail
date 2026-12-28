using System.Net;
using System.Net.Http.Headers;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Audio;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace AzuraPortail.Api.Tests;

public sealed class RequestSizeTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/api/session")]
    [InlineData("/api/invitations/accept")]
    [InlineData("/api/studio/v1/pair")]
    public async Task A_route_open_without_session_reads_a_few_kilobytes_only(string path)
    {
        await using var host = await PortalHost.StartAsync(kestrel: true);
        using var client = host.Raw();
        using var body = new ByteArrayContent([.. Enumerable.Repeat((byte)' ', 8 * 1024)]);
        body.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        var response = await client.PostAsync(path, body, Token);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task Every_body_is_capped_just_above_an_upload_chunk()
    {
        await using var host = await PortalHost.StartAsync(kestrel: true);

        var limits = host.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value.Limits;

        Assert.Equal(RequestBody.MaxBytes, limits.MaxRequestBodySize);
        Assert.True(RequestBody.MaxBytes > AudioRules.ChunkBytes);
    }
}
