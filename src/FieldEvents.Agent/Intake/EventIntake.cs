using FieldEvents.Agent.Outbox;
using FieldEvents.Contracts;

namespace FieldEvents.Agent.Intake;

public enum IntakeStatus { Accepted, Duplicate, Invalid }

public sealed record IntakeResult(IntakeStatus Status, Guid? IngestionId, IReadOnlyDictionary<string, string[]>? Errors = null);

/// <summary>
/// Single entry point for every source (push or pull): validate -> normalise -> persist to the
/// durable outbox -> wake the forwarder. Once this returns Accepted, the event survives
/// a server outage AND an agent restart.
/// </summary>
public sealed class EventIntake(IOutbox outbox, ForwardSignal signal, TimeProvider clock, ILogger<EventIntake> logger)
{
    public async Task<IntakeResult> AcceptAsync(string sourceId, SourceEventPayload p, CancellationToken ct)
    {
        var errors = Validate(p);
        if (errors.Count > 0) return new IntakeResult(IntakeStatus.Invalid, null, errors);

        var now = clock.GetUtcNow();
        var request = new IngestEventRequest(
            IngestionId: Guid.CreateVersion7(now), // time-ordered: nicer index locality on the server
            SourceId: sourceId,
            ExternalId: p.ExternalId,
            Title: p.Title.Trim(),
            Description: p.Description,
            Latitude: p.Latitude,
            Longitude: p.Longitude,
            Priority: p.Priority,
            OccurredAt: p.OccurredAt ?? now,
            AgentReceivedAt: now);

        var enqueued = await outbox.EnqueueAsync(request, ct);
        if (!enqueued.Created)
        {
            logger.LogInformation("Source {SourceId} re-sent external id {ExternalId}; ignored", sourceId, p.ExternalId);
            return new IntakeResult(IntakeStatus.Duplicate, enqueued.IngestionId);
        }

        signal.Notify();
        logger.LogInformation("Accepted event {IngestionId} from {SourceId}", request.IngestionId, sourceId);
        return new IntakeResult(IntakeStatus.Accepted, request.IngestionId);
    }

    private static Dictionary<string, string[]> Validate(SourceEventPayload p)
    {
        var e = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(p.Title) || p.Title.Length > 200) e["title"] = ["Required, max 200 chars."];
        if (p.Description?.Length > 2000) e["description"] = ["Max 2000 chars."];
        if (p.ExternalId?.Length > 100) e["externalId"] = ["Max 100 chars."];
        if (p.Latitude is < -90 or > 90) e["latitude"] = ["Out of range."];
        if (p.Longitude is < -180 or > 180) e["longitude"] = ["Out of range."];
        if ((p.Latitude is null) != (p.Longitude is null)) e["location"] = ["Latitude and longitude must be provided together."];
        if (p.Priority is not null && !new[] { "Low", "Normal", "High", "Critical" }.Contains(p.Priority, StringComparer.OrdinalIgnoreCase))
            e["priority"] = ["Low | Normal | High | Critical."];
        return e;
    }
}

/// <summary>Lightweight "wake up" signal so the forwarder sends immediately instead of waiting for its poll interval.</summary>
public sealed class ForwardSignal
{
    private readonly SemaphoreSlim _sem = new(0, 1);
    public void Notify() { try { _sem.Release(); } catch (SemaphoreFullException) { /* already signalled */ } }
    public Task WaitAsync(TimeSpan timeout, CancellationToken ct) => _sem.WaitAsync(timeout, ct);
}
