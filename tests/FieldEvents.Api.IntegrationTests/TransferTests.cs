using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FieldEvents.Contracts;
using Microsoft.AspNetCore.SignalR.Client;

namespace FieldEvents.Api.IntegrationTests;

public sealed class TransferTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _f;
    public TransferTests(ApiFactory f) => _f = f;

    private sealed record Notification(string Type, string Title, string Body, string Url, JsonElement Payload);

    [Fact]
    public async Task Transfer_notifies_both_technicians_and_moves_access_to_the_new_one()
    {
        var dispatcher = _f.Authorized(await _f.CreateClient().LoginAsync("dispatcher"));
        var fromToken = await _f.CreateClient().LoginAsync("tech1");
        var toToken = await _f.CreateClient().LoginAsync("tech2");
        var fromTech = _f.Authorized(fromToken);
        var toTech = _f.Authorized(toToken);

        var id = (await (await _f.AgentClient().PostAsJsonAsync("/api/v1/ingest/events", TestHelpers.NewIngest("Broken pump")))
            .Content.ReadFromJsonAsync<IngestEventResponse>())!.EventId;
        Assert.Equal(HttpStatusCode.NoContent,
            (await dispatcher.PostAsJsonAsync($"/api/events/{id}/assign", new { technicianId = ApiFactory.Tech1Id })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await fromTech.GetAsync($"/api/events/{id}")).StatusCode);

        // Both technicians are online; collect the notifications about this event only.
        await using var fromHub = await _f.ConnectHubAsync(fromToken);
        await using var toHub = await _f.ConnectHubAsync(toToken);
        var fromInbox = Inbox(fromHub, id);
        var toInbox = Inbox(toHub, id);

        // The current technician hands the event over.
        Assert.Equal(HttpStatusCode.NoContent,
            (await fromTech.PostAsJsonAsync($"/api/events/{id}/transfer", new { toTechnicianId = ApiFactory.Tech2Id, note = "needs a welder" })).StatusCode);

        var removed = await Next(fromInbox);
        Assert.Equal("EventUnassigned", removed.Type);
        Assert.Contains("הועבר לטכנאי אחר", removed.Title);

        var assigned = await Next(toInbox);
        Assert.Equal("EventAssigned", assigned.Type);
        Assert.Contains("הועבר אליך", assigned.Title);
        Assert.Equal($"/technician/events/{id}", assigned.Url);

        // Access moved with the event.
        Assert.Equal(HttpStatusCode.NotFound, (await fromTech.GetAsync($"/api/events/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await toTech.GetAsync($"/api/events/{id}")).StatusCode);
        var mine = await toTech.GetFromJsonAsync<JsonElement[]>("/api/events");
        Assert.Contains(mine!, e => e.GetProperty("id").GetGuid() == id);
    }

    private static System.Threading.Channels.Channel<Notification> Inbox(HubConnection hub, Guid eventId)
    {
        var inbox = System.Threading.Channels.Channel.CreateUnbounded<Notification>();
        hub.On<Notification>("notification", n =>
        {
            var p = n.Payload;
            var id = p.TryGetProperty("id", out var a) ? a.GetGuid() : p.TryGetProperty("eventId", out var b) ? b.GetGuid() : Guid.Empty;
            if (id == eventId) inbox.Writer.TryWrite(n);
        });
        return inbox;
    }

    private static async Task<Notification> Next(System.Threading.Channels.Channel<Notification> inbox) =>
        await inbox.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
}
