using System.Net;
using FieldEvents.Agent.Configuration;
using FieldEvents.Agent.Forwarding;
using FieldEvents.Agent.Intake;
using FieldEvents.Agent.Outbox;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace FieldEvents.Agent.Tests;

/// <summary>
/// Reliability guarantees of the Agent: nothing is lost while the server is down,
/// duplicates from sources are suppressed, poison messages do not block the queue.
/// </summary>
public sealed class AgentPipelineTests : IAsyncLifetime
{
    private readonly string _db = Path.Combine(Path.GetTempPath(), $"agent-outbox-{Guid.NewGuid():N}.db");
    private readonly FakeServer _server = new();
    private IOptions<AgentOptions> _options = default!;
    private SqliteOutbox _outbox = default!;
    private EventIntake _intake = default!;
    private OutboxForwarder _forwarder = default!;

    public async Task InitializeAsync()
    {
        _options = Options.Create(new AgentOptions { OutboxPath = _db, AgentKey = "k" });
        _outbox = new SqliteOutbox(_options, TimeProvider.System);
        await _outbox.InitializeAsync(default);
        var signal = new ForwardSignal();
        _intake = new EventIntake(_outbox, signal, TimeProvider.System, NullLogger<EventIntake>.Instance);
        var http = new HttpClient(_server) { BaseAddress = new Uri("https://server.test/") };
        _forwarder = new OutboxForwarder(_outbox, new CentralServerClient(http, NullLogger<CentralServerClient>.Instance),
            signal, _options, TimeProvider.System, NullLogger<OutboxForwarder>.Instance);
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        File.Delete(_db);
        return Task.CompletedTask;
    }

    private static SourceEventPayload Payload(string? ext = "E-1") =>
        new(ext, "Smoke detected", "Building 4", 31.77, 35.21, "High", DateTimeOffset.UtcNow);

    [Fact]
    public async Task Event_is_kept_while_server_is_down_and_delivered_when_it_recovers()
    {
        _server.Status = HttpStatusCode.ServiceUnavailable;
        var accepted = await _intake.AcceptAsync("sensor-gateway", Payload(), default);
        Assert.Equal(IntakeStatus.Accepted, accepted.Status);

        await _forwarder.DrainOnceAsync(default);
        var stats = await _outbox.GetStatsAsync(default);
        Assert.Equal(1, stats.Pending);   // not lost
        Assert.Equal(0, stats.Delivered);

        // Simulate "retry time has come" and server back online.
        _server.Status = HttpStatusCode.Created;
        await using (var c = new SqliteConnection($"Data Source={_db}"))
        {
            await c.OpenAsync();
            await using var cmd = c.CreateCommand();
            cmd.CommandText = "UPDATE Outbox SET NextAttemptAt = 0";
            await cmd.ExecuteNonQueryAsync();
        }
        await _forwarder.DrainOnceAsync(default);

        stats = await _outbox.GetStatsAsync(default);
        Assert.Equal(0, stats.Pending);
        Assert.Equal(1, stats.Delivered);
        Assert.All(_server.Received, r => Assert.Equal(accepted.IngestionId, r)); // same idempotency key on every attempt
    }

    [Fact]
    public async Task Event_survives_agent_restart()
    {
        _server.Status = HttpStatusCode.ServiceUnavailable;
        await _intake.AcceptAsync("sensor-gateway", Payload(), default);

        // "Restart": brand-new outbox instance over the same file.
        SqliteConnection.ClearAllPools();
        var reopened = new SqliteOutbox(_options, TimeProvider.System);
        await reopened.InitializeAsync(default);
        Assert.Equal(1, (await reopened.GetStatsAsync(default)).Pending);
    }

    [Fact]
    public async Task Same_external_id_from_same_source_is_accepted_once()
    {
        var first = await _intake.AcceptAsync("sensor-gateway", Payload("X-9"), default);
        var again = await _intake.AcceptAsync("sensor-gateway", Payload("X-9"), default);
        var otherSource = await _intake.AcceptAsync("municipal-crm", Payload("X-9"), default);

        Assert.Equal(IntakeStatus.Accepted, first.Status);
        Assert.Equal(IntakeStatus.Duplicate, again.Status);
        Assert.Equal(first.IngestionId, again.IngestionId);
        Assert.Equal(IntakeStatus.Accepted, otherSource.Status);
    }

    [Fact]
    public async Task Rejected_message_goes_to_dead_letter_and_does_not_block_others()
    {
        _server.RejectTitle = "BAD";
        await _intake.AcceptAsync("s", Payload("1") with { Title = "BAD" }, default);
        await _intake.AcceptAsync("s", Payload("2"), default);

        await _forwarder.DrainOnceAsync(default);

        var stats = await _outbox.GetStatsAsync(default);
        Assert.Equal(1, stats.DeadLetter);
        Assert.Equal(1, stats.Delivered);
        Assert.Equal(0, stats.Pending);
    }

    [Fact]
    public async Task Invalid_source_payload_is_rejected_before_queueing()
    {
        var r = await _intake.AcceptAsync("s", Payload() with { Title = "", Latitude = 200 }, default);
        Assert.Equal(IntakeStatus.Invalid, r.Status);
        Assert.Equal(0, (await _outbox.GetStatsAsync(default)).Pending);
    }

    [Fact]
    public void Backoff_grows_exponentially_and_is_capped()
    {
        Assert.InRange(_forwarder.Backoff(1).TotalSeconds, 1.6, 2);
        Assert.InRange(_forwarder.Backoff(5).TotalSeconds, 25.6, 32);
        // The cap (5 minutes) holds after jitter, on every draw.
        for (var i = 0; i < 200; i++)
            Assert.InRange(_forwarder.Backoff(50).TotalSeconds, 240, 300);
    }

    private sealed class FakeServer : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = HttpStatusCode.Created;
        public string? RejectTitle { get; set; }
        public List<Guid> Received { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = await request.Content!.ReadAsStringAsync(ct);
            var doc = System.Text.Json.JsonDocument.Parse(body).RootElement;
            Received.Add(doc.GetProperty("ingestionId").GetGuid());
            if (RejectTitle is not null && doc.GetProperty("title").GetString() == RejectTitle)
                return new HttpResponseMessage(HttpStatusCode.BadRequest);
            return new HttpResponseMessage(Status);
        }
    }
}
