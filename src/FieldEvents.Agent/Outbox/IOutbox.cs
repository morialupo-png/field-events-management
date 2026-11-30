using FieldEvents.Contracts;

namespace FieldEvents.Agent.Outbox;

public sealed record EnqueueResult(Guid IngestionId, bool Created);

public sealed record OutboxItem(Guid IngestionId, IngestEventRequest Request, int Attempts);

/// <summary>
/// Durable store-and-forward queue (Transactional Outbox pattern, agent side).
/// Guarantees at-least-once delivery; the server's idempotency on IngestionId turns it into
/// effectively-exactly-once storage.
/// </summary>
public interface IOutbox
{
    Task InitializeAsync(CancellationToken ct);
    Task<EnqueueResult> EnqueueAsync(IngestEventRequest request, CancellationToken ct);
    Task<IReadOnlyList<OutboxItem>> GetDueAsync(int max, CancellationToken ct);
    Task MarkDeliveredAsync(Guid ingestionId, CancellationToken ct);
    Task MarkFailedAsync(Guid ingestionId, string error, DateTimeOffset nextAttemptAt, CancellationToken ct);
    /// <summary>Permanent failure (e.g. server rejected as invalid) - kept for manual inspection, never retried.</summary>
    Task MarkDeadLetterAsync(Guid ingestionId, string error, CancellationToken ct);
    Task<OutboxStats> GetStatsAsync(CancellationToken ct);
    Task PurgeDeliveredAsync(DateTimeOffset olderThan, CancellationToken ct);
}

public sealed record OutboxStats(int Pending, int DeadLetter, int Delivered, DateTimeOffset? OldestPendingCreatedAt);
