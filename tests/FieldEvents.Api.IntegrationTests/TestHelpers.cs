using System.Net.Http.Headers;
using System.Net.Http.Json;
using FieldEvents.Contracts;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;

namespace FieldEvents.Api.IntegrationTests;

internal static class TestHelpers
{
    public sealed record LoginResponse(string AccessToken, DateTimeOffset ExpiresAt, Guid UserId, string DisplayName, string Role);

    public static async Task<string> LoginAsync(this HttpClient client, string user)
    {
        var res = await client.PostAsJsonAsync("/api/auth/login", new { userName = user, password = "Demo123!" });
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<LoginResponse>())!.AccessToken;
    }

    public static HttpClient Authorized(this ApiFactory f, string token)
    {
        var c = f.CreateClient();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return c;
    }

    public static HttpClient AgentClient(this ApiFactory f, string key = ApiFactory.AgentKey)
    {
        var c = f.CreateClient();
        c.DefaultRequestHeaders.Add(AgentHeaders.AgentId, ApiFactory.AgentId);
        c.DefaultRequestHeaders.Add(AgentHeaders.AgentKey, key);
        return c;
    }

    public static IngestEventRequest NewIngest(string title = "Water leak", Guid? id = null) => new(
        id ?? Guid.NewGuid(), "sensor-gateway", "ext-" + Guid.NewGuid().ToString("N")[..6], title, "Pipe burst on main street",
        31.77, 35.21, "High", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);

    public static async Task<HubConnection> ConnectHubAsync(this ApiFactory f, string token)
    {
        var conn = new HubConnectionBuilder()
            .WithUrl(new Uri(f.Server.BaseAddress, "/hubs/notifications"), o =>
            {
                o.Transports = HttpTransportType.LongPolling; // TestServer: no real sockets
                o.HttpMessageHandlerFactory = _ => f.Server.CreateHandler();
                o.AccessTokenProvider = () => Task.FromResult<string?>(token);
            })
            .Build();
        await conn.StartAsync();
        return conn;
    }
}
