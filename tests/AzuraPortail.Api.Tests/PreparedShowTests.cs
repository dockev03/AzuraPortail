using System.Net;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Infrastructure.Accounts;
using Xunit;

namespace AzuraPortail.Api.Tests;

/// <summary>VT-06 et VT-07 : chaque route contrôle les droits côté serveur.</summary>
public sealed class PreparedShowTests
{
    [Theory]
    [InlineData(Role.Contributor)]
    [InlineData(Role.Editor)]
    [InlineData(Role.Sales)]
    [InlineData(Role.MusicProgrammer)]
    public async Task An_unknown_list_is_never_revealed(Role role)
    {
        await using var host = await PortalHost.StartAsync();
        await host.AdminAsync();
        await host.AddUserAsync("u@example.test", AccessMatrix.RequiresOtp(role), new Grant(role, null));
        var client = await host.SignInAsync("u@example.test");
        var id = Guid.CreateVersion7();
        var path = $"/api/prepared-shows/{id}";

        Assert.Empty((await client.JsonAsync("/api/prepared-shows")).GetProperty("slots").EnumerateArray());
        foreach (var response in new[]
        {
            await client.PostAsync("/api/prepared-shows", new { date = "2026-06-10", blockKey = id }),
            await client.GetAsync(path),
            await client.DeleteAsync(path),
            await client.PostAsync($"{path}/titles", new { revision = 0, afterId = (Guid?)null, trackId = id }),
            await client.PutAsync($"{path}/titles/{id}", new { revision = 0, trackId = id }),
            await client.PostAsync($"{path}/titles/{id}/move", new { revision = 0, step = 1 }),
            await client.DeleteAsync($"{path}/titles/{id}?revision=0"),
            await client.PostAsync($"{path}/voices", new { revision = 0, afterId = id, soundId = id }),
            await client.PutAsync($"{path}/voices/{id}", new { revision = 0 }),
            await client.DeleteAsync($"{path}/voices/{id}?revision=0"),
        })
        {
            Assert.Equal((HttpStatusCode.NotFound, "prepared_not_found"),
                (response.StatusCode, await PortalClient.CodeAsync(response)));
        }
    }
}
