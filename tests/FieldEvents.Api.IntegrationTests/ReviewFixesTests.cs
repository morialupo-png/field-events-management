using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FieldEvents.Application.Abstractions;
using FieldEvents.Contracts;
using FieldEvents.Domain.Users;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace FieldEvents.Api.IntegrationTests;

/// <summary>Regression tests for the fixes made after the external code review.</summary>
public sealed class ReviewFixesTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _f;
    public ReviewFixesTests(ApiFactory f) => _f = f;

    private async Task<Guid> IngestAsync()
    {
        var res = await _f.AgentClient().PostAsJsonAsync("/api/v1/ingest/events", TestHelpers.NewIngest());
        return (await res.Content.ReadFromJsonAsync<IngestEventResponse>())!.EventId;
    }

    [Fact]
    public async Task Push_subscription_is_accepted_only_for_known_push_services()
    {
        // One login for all cases: the login endpoint is rate-limited.
        var tech = _f.Authorized(await _f.CreateClient().LoginAsync("tech1"));
        async Task<HttpStatusCode> Subscribe(string endpoint) =>
            (await tech.PostAsJsonAsync("/api/push/subscriptions", new { endpoint, keys = new { p256dh = "k", auth = "a" } })).StatusCode;

        string[] rejected =
        [
            "https://10.0.0.5/push",                          // internal IP
            "https://localhost/push",                         // loopback name
            "https://internal.example.org/push",              // arbitrary host
            "https://fcm.googleapis.com.evil.example/push",   // suffix trick
            "https://fcm.googleapis.com:8443/fcm/send/abc",   // non-default port
            "http://fcm.googleapis.com/fcm/send/abc"          // not https
        ];
        foreach (var e in rejected) Assert.True(await Subscribe(e) == HttpStatusCode.BadRequest, e);

        string[] accepted =
        [
            "https://fcm.googleapis.com/fcm/send/abc",
            "https://updates.push.services.mozilla.com/wpush/v2/abc",
            "https://web.push.apple.com/abc"
        ];
        foreach (var e in accepted) Assert.True(await Subscribe(e) == HttpStatusCode.NoContent, e);
    }

    [Fact]
    public async Task Technician_gets_transfer_targets_without_workload_and_cannot_read_workload()
    {
        var tech = _f.Authorized(await _f.CreateClient().LoginAsync("tech1"));

        Assert.Equal(HttpStatusCode.Forbidden, (await tech.GetAsync("/api/technicians")).StatusCode);

        var targets = await tech.GetFromJsonAsync<JsonElement[]>("/api/technicians/transfer-targets");
        Assert.Contains(targets!, t => t.GetProperty("id").GetGuid() == ApiFactory.Tech2Id);
        Assert.All(targets!, t => Assert.False(t.TryGetProperty("activeEventCount", out _)));

        var dispatcher = _f.Authorized(await _f.CreateClient().LoginAsync("dispatcher"));
        var workload = await dispatcher.GetFromJsonAsync<JsonElement[]>("/api/technicians");
        Assert.All(workload!, t => Assert.True(t.TryGetProperty("activeEventCount", out _)));
    }

    [Fact]
    public async Task Saved_action_succeeds_even_if_building_the_notification_fails()
    {
        var id = await IngestAsync();

        // Same database, but the post-commit name lookup throws.
        using var failing = _f.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            var original = s.Single(d => d.ServiceType == typeof(IUserRepository));
            s.Remove(original);
            s.AddScoped<IUserRepository>(sp => new NamesLookupFails(
                (IUserRepository)ActivatorUtilities.CreateInstance(sp, original.ImplementationType!)));
        }));
        var token = await failing.CreateClient().LoginAsync("dispatcher");
        var dispatcher = failing.CreateClient();
        dispatcher.DefaultRequestHeaders.Authorization = new("Bearer", token);

        var res = await dispatcher.PutAsJsonAsync($"/api/events/{id}/priority", new { priority = "Critical" });
        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);

        var normal = _f.Authorized(await _f.CreateClient().LoginAsync("dispatcher"));
        var details = await normal.GetFromJsonAsync<JsonElement>($"/api/events/{id}");
        Assert.Equal("Critical", details.GetProperty("event").GetProperty("priority").GetString());
    }

    private sealed class NamesLookupFails(IUserRepository inner) : IUserRepository
    {
        public Task<AppUser?> GetAsync(Guid id, CancellationToken ct) => inner.GetAsync(id, ct);
        public Task<AppUser?> FindByUserNameAsync(string userName, CancellationToken ct) => inner.FindByUserNameAsync(userName, ct);
        public Task<IReadOnlyList<AppUser>> ListByRoleAsync(UserRole role, CancellationToken ct) => inner.ListByRoleAsync(role, ct);
        public Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(IEnumerable<Guid> ids, CancellationToken ct) =>
            throw new InvalidOperationException("name lookup failed");
    }
}
