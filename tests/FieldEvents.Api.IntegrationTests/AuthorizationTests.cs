using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FieldEvents.Contracts;

namespace FieldEvents.Api.IntegrationTests;

/// <summary>Server-side enforcement of role separation and data scoping.</summary>
public sealed class AuthorizationTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _f;
    public AuthorizationTests(ApiFactory f) => _f = f;

    private async Task<Guid> IngestAsync()
    {
        var res = await _f.AgentClient().PostAsJsonAsync("/api/v1/ingest/events", TestHelpers.NewIngest());
        return (await res.Content.ReadFromJsonAsync<IngestEventResponse>())!.EventId;
    }

    [Fact]
    public async Task Technician_cannot_assign_events()
    {
        var id = await IngestAsync();
        var tech = _f.Authorized(await _f.CreateClient().LoginAsync("tech1"));
        var res = await tech.PostAsJsonAsync($"/api/events/{id}/assign", new { technicianId = ApiFactory.Tech1Id });
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Technician_sees_only_own_events_and_cannot_open_others()
    {
        var mine = await IngestAsync();
        var other = await IngestAsync();
        var dispatcher = _f.Authorized(await _f.CreateClient().LoginAsync("dispatcher"));
        (await dispatcher.PostAsJsonAsync($"/api/events/{mine}/assign", new { technicianId = ApiFactory.Tech1Id })).EnsureSuccessStatusCode();
        (await dispatcher.PostAsJsonAsync($"/api/events/{other}/assign", new { technicianId = ApiFactory.Tech2Id })).EnsureSuccessStatusCode();

        var tech1 = _f.Authorized(await _f.CreateClient().LoginAsync("tech1"));
        var list = await tech1.GetFromJsonAsync<JsonElement[]>("/api/events");
        Assert.Contains(list!, e => e.GetProperty("id").GetGuid() == mine);
        Assert.DoesNotContain(list!, e => e.GetProperty("id").GetGuid() == other);

        Assert.Equal(HttpStatusCode.NotFound, (await tech1.GetAsync($"/api/events/{other}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await tech1.PostAsync($"/api/events/{other}/transitions/StartWork", null)).StatusCode);
    }

    [Fact]
    public async Task Illegal_transition_returns_409_and_history_is_recorded_for_legal_ones()
    {
        var id = await IngestAsync();
        var dispatcher = _f.Authorized(await _f.CreateClient().LoginAsync("dispatcher"));
        var tech1 = _f.Authorized(await _f.CreateClient().LoginAsync("tech1"));

        (await dispatcher.PostAsJsonAsync($"/api/events/{id}/assign", new { technicianId = ApiFactory.Tech1Id })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await tech1.PostAsync($"/api/events/{id}/transitions/Complete", null)).StatusCode);
        (await tech1.PostAsync($"/api/events/{id}/transitions/StartWork", null)).EnsureSuccessStatusCode();
        (await tech1.PostAsJsonAsync($"/api/events/{id}/transfer", new { toTechnicianId = ApiFactory.Tech2Id, note = "shift end" })).EnsureSuccessStatusCode();

        var details = await dispatcher.GetFromJsonAsync<JsonElement>($"/api/events/{id}");
        var history = details.GetProperty("history").EnumerateArray().Select(h => h.GetProperty("toStatus").GetString()!).ToArray();
        Assert.Equal(["New", "Assigned", "InProgress", "Assigned"], history);
        Assert.Equal(ApiFactory.Tech2Id, details.GetProperty("event").GetProperty("assignedTechnicianId").GetGuid());
    }

    [Fact]
    public async Task Endpoints_require_authentication()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _f.CreateClient().GetAsync("/api/events")).StatusCode);
        var bad = await _f.CreateClient().PostAsJsonAsync("/api/auth/login", new { userName = "dispatcher", password = "wrong" });
        Assert.Equal(HttpStatusCode.Unauthorized, bad.StatusCode);
    }
}
