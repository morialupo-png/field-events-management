using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FieldEvents.Contracts;
using Microsoft.AspNetCore.SignalR.Client;

namespace FieldEvents.Api.IntegrationTests;

/// <summary>The required E2E flow (server half): Agent -> API -> DB -> dispatcher notified in real time.</summary>
public sealed class IngestionFlowTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _f;
    public IngestionFlowTests(ApiFactory f) => _f = f;

    public sealed record Notification(string Type, string Title, string Body, string Url, JsonElement Payload);

    [Fact]
    public async Task Ingested_event_is_persisted_and_pushed_to_connected_dispatcher()
    {
        var token = await _f.CreateClient().LoginAsync("dispatcher");
        await using var hub = await _f.ConnectHubAsync(token);
        var received = new TaskCompletionSource<Notification>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On<Notification>("notification", n => { if (n.Type == "EventCreated") received.TrySetResult(n); });

        var request = TestHelpers.NewIngest("Gas smell reported");
        var res = await _f.AgentClient().PostAsJsonAsync("/api/v1/ingest/events", request);

        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<IngestEventResponse>();

        var n = await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Contains("Gas smell reported", n.Title);
        Assert.Equal(body!.EventId, n.Payload.GetProperty("id").GetGuid());
        Assert.Equal($"/dispatcher/events/{body.EventId}", n.Url);

        // Persisted, with initial history entry
        var details = await _f.Authorized(token).GetFromJsonAsync<JsonElement>($"/api/events/{body.EventId}");
        Assert.Equal("New", details.GetProperty("event").GetProperty("status").GetString());
        Assert.Equal(1, details.GetProperty("history").GetArrayLength());
    }

    [Fact]
    public async Task Retried_ingestion_with_same_id_is_idempotent()
    {
        var request = TestHelpers.NewIngest();
        var agent = _f.AgentClient();

        var first = await agent.PostAsJsonAsync("/api/v1/ingest/events", request);
        var second = await agent.PostAsJsonAsync("/api/v1/ingest/events", request);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var a = await first.Content.ReadFromJsonAsync<IngestEventResponse>();
        var b = await second.Content.ReadFromJsonAsync<IngestEventResponse>();
        Assert.Equal(a!.EventId, b!.EventId);
        Assert.True(b.Duplicate);
    }

    [Fact]
    public async Task Same_source_event_with_new_ingestion_id_is_not_duplicated()
    {
        // Simulates an Agent that lost its outbox and received the same event again from the source.
        var first = TestHelpers.NewIngest();
        var resent = first with { IngestionId = Guid.NewGuid() };
        var agent = _f.AgentClient();

        var a = await (await agent.PostAsJsonAsync("/api/v1/ingest/events", first)).Content.ReadFromJsonAsync<IngestEventResponse>();
        var res = await agent.PostAsJsonAsync("/api/v1/ingest/events", resent);
        var b = await res.Content.ReadFromJsonAsync<IngestEventResponse>();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(a!.EventId, b!.EventId);
        Assert.True(b.Duplicate);
    }

    [Fact]
    public async Task Ingestion_requires_valid_agent_key()
    {
        var res = await _f.AgentClient("wrong-key").PostAsJsonAsync("/api/v1/ingest/events", TestHelpers.NewIngest());
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);

        var anonymous = await _f.CreateClient().PostAsJsonAsync("/api/v1/ingest/events", TestHelpers.NewIngest());
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Fact]
    public async Task User_token_cannot_ingest_and_agent_key_cannot_read_events()
    {
        var token = await _f.CreateClient().LoginAsync("dispatcher");
        var userIngest = await _f.Authorized(token).PostAsJsonAsync("/api/v1/ingest/events", TestHelpers.NewIngest());
        Assert.True(userIngest.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden);

        var agentRead = await _f.AgentClient().GetAsync("/api/events");
        Assert.True(agentRead.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Invalid_payload_is_rejected_with_400()
    {
        var bad = TestHelpers.NewIngest() with { Title = "", Latitude = 120 };
        var res = await _f.AgentClient().PostAsJsonAsync("/api/v1/ingest/events", bad);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }
}
