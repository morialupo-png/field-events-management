using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FieldEvents.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.SignalR.Client;

namespace FieldEvents.Api.IntegrationTests;

/// <summary>Regression tests for the fixes made after the second external review.</summary>
public sealed class FinalReviewFixesTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _f;
    public FinalReviewFixesTests(ApiFactory f) => _f = f;

    public sealed record Notification(string Type, string Title, string Body, string Url, JsonElement Payload);

    [Fact]
    public async Task Dispatcher_changes_reach_the_assigned_technician_in_real_time()
    {
        var dispatcher = _f.Authorized(await _f.CreateClient().LoginAsync("dispatcher"));
        var techToken = await _f.CreateClient().LoginAsync("tech1");
        await using var hub = await _f.ConnectHubAsync(techToken);

        var id = (await (await _f.AgentClient().PostAsJsonAsync("/api/v1/ingest/events", TestHelpers.NewIngest("Pump failure")))
            .Content.ReadFromJsonAsync<IngestEventResponse>())!.EventId;

        // Notifications about this event only, in arrival order.
        var inbox = System.Threading.Channels.Channel.CreateUnbounded<Notification>();
        hub.On<Notification>("notification", n =>
        {
            var p = n.Payload;
            var eventId = p.TryGetProperty("id", out var a) ? a.GetGuid() : p.TryGetProperty("eventId", out var b) ? b.GetGuid() : Guid.Empty;
            if (eventId == id) inbox.Writer.TryWrite(n);
        });
        async Task<Notification> Next() => await inbox.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(HttpStatusCode.NoContent, (await dispatcher.PostAsJsonAsync($"/api/events/{id}/assign", new { technicianId = ApiFactory.Tech1Id })).StatusCode);
        Assert.Equal("EventAssigned", (await Next()).Type);

        // Priority change by the dispatcher -> technician gets the updated event.
        await dispatcher.PutAsJsonAsync($"/api/events/{id}/priority", new { priority = "Critical" });
        var updated = await Next();
        Assert.Equal("EventUpdated", updated.Type);
        Assert.Equal("Critical", updated.Payload.GetProperty("priority").GetString());

        // Unassign by the dispatcher -> technician is told the event left their list.
        await dispatcher.PostAsJsonAsync($"/api/events/{id}/transitions/Unassign", new { });
        var unassigned = await Next();
        Assert.Equal("EventUnassigned", unassigned.Type);
        Assert.Contains("ההקצאה הוסרה", unassigned.Title);

        // Cancel of an assigned event -> technician is told it was cancelled.
        await dispatcher.PostAsJsonAsync($"/api/events/{id}/assign", new { technicianId = ApiFactory.Tech1Id });
        Assert.Equal("EventAssigned", (await Next()).Type);
        Assert.Equal(HttpStatusCode.NoContent, (await dispatcher.PostAsJsonAsync($"/api/events/{id}/transitions/Cancel", new { note = "false alarm" })).StatusCode);
        var cancelled = await Next();
        Assert.Equal("EventUnassigned", cancelled.Type);
        Assert.Contains("בוטל", cancelled.Title);
    }

    [Fact]
    public async Task Production_database_gets_no_demo_users()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"fe-prod-{Guid.NewGuid():N}.db");
        await using var production = _f.WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Production");
            b.UseSetting("Database:Provider", "Sqlite");
            b.UseSetting("ConnectionStrings:FieldEvents", $"Data Source={dbPath}");
        });

        var res = await production.CreateClient().PostAsJsonAsync("/api/auth/login", new { userName = "dispatcher", password = "Demo123!" });
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }
}
