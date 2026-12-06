using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace FieldEvents.Agent.Tests;

/// <summary>The Agent's intake endpoint accepts plain HTTP only where it is explicitly allowed (local demo).</summary>
public sealed class HttpsIntakeTests
{
    private const string SourceKey = "dev-source-key-sensor";
    private const string SourceKeyHash = "A7F484F3521C19C3CF978E115D26C73D0028AB9B9EEE5EB807ECD30416D53B91";

    private static WebApplicationFactory<Program> Agent(string environment) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment(environment);
            b.UseSetting("Agent:AgentKey", "test-agent-key");
            b.UseSetting("Agent:ServerBaseUrl", "https://localhost:1");   // nothing listens: events stay queued
            b.UseSetting("Agent:OutboxPath", Path.Combine(Path.GetTempPath(), $"agent-https-{Guid.NewGuid():N}.db"));
            b.UseSetting("Agent:Sources:0:Id", "sensor-gateway");
            b.UseSetting("Agent:Sources:0:Type", "Webhook");
            b.UseSetting("Agent:Sources:0:ApiKeyHash", SourceKeyHash);
        });

    private static async Task<HttpStatusCode> SendAsync(WebApplicationFactory<Program> agent, string scheme)
    {
        var client = agent.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri($"{scheme}://localhost") });
        var req = new HttpRequestMessage(HttpMethod.Post, "/sources/sensor-gateway/events")
        {
            Content = JsonContent.Create(new
            {
                externalId = $"T-{Guid.NewGuid():N}", title = "בדיקה", description = "d",
                latitude = 31.77, longitude = 35.21, priority = "High"
            })
        };
        req.Headers.Add("X-Source-Key", SourceKey);
        return (await client.SendAsync(req)).StatusCode;
    }

    [Fact]
    public async Task Production_rejects_plain_http_and_accepts_https()
    {
        await using var agent = Agent("Production");
        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(agent, "http"));
        Assert.Equal(HttpStatusCode.Accepted, await SendAsync(agent, "https"));
    }

    [Fact]
    public async Task Development_allows_plain_http_for_the_local_demo()
    {
        await using var agent = Agent("Development");
        Assert.Equal(HttpStatusCode.Accepted, await SendAsync(agent, "http"));
    }
}
