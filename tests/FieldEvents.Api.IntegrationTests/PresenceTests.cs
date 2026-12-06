using System.Net.Http.Json;
using System.Text.Json;

namespace FieldEvents.Api.IntegrationTests;

public sealed class PresenceTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _f;
    public PresenceTests(ApiFactory f) => _f = f;

    [Fact]
    public async Task Technician_is_online_while_hub_connection_is_open()
    {
        var dispatcher = _f.Authorized(await _f.CreateClient().LoginAsync("dispatcher"));
        async Task<bool> IsOnline() => (await dispatcher.GetFromJsonAsync<JsonElement[]>("/api/technicians"))!
            .Single(t => t.GetProperty("id").GetGuid() == ApiFactory.Tech2Id).GetProperty("isOnline").GetBoolean();

        Assert.False(await IsOnline());
        var conn = await _f.ConnectHubAsync(await _f.CreateClient().LoginAsync("tech2"));
        Assert.True(await IsOnline());
        await conn.DisposeAsync();
        await Task.Delay(300);
        Assert.False(await IsOnline());
    }

    [Fact]
    public async Task Technician_with_two_tabs_stays_online_until_the_last_one_closes()
    {
        var dispatcher = _f.Authorized(await _f.CreateClient().LoginAsync("dispatcher"));
        async Task<bool> IsOnline() => (await dispatcher.GetFromJsonAsync<JsonElement[]>("/api/technicians"))!
            .Single(t => t.GetProperty("id").GetGuid() == ApiFactory.Tech3Id).GetProperty("isOnline").GetBoolean();

        var token = await _f.CreateClient().LoginAsync("tech3");
        var tab1 = await _f.ConnectHubAsync(token);
        var tab2 = await _f.ConnectHubAsync(token);
        Assert.True(await IsOnline());

        await tab1.DisposeAsync();                 // one tab closed: still online
        await Task.Delay(300);
        Assert.True(await IsOnline());

        await tab2.DisposeAsync();                 // last tab closed: offline
        await Task.Delay(300);
        Assert.False(await IsOnline());
    }
}
