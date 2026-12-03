using FieldEvents.Agent.Configuration;
using FieldEvents.Agent.Intake;
using FieldEvents.Agent.Outbox;
using Microsoft.Extensions.Options;

namespace FieldEvents.Agent.Forwarding;

/// <summary>
/// Background loop that drains the outbox to the central server.
/// * Wakes immediately when a new event is accepted (low latency), or every few seconds (retries).
/// * Exponential back-off with jitter per message while the server is down - no request storm on recovery.
/// * Permanent rejections go to dead-letter so one bad message never blocks the queue.
/// </summary>
public sealed class OutboxForwarder(
    IOutbox outbox,
    CentralServerClient server,
    ForwardSignal signal,
    IOptions<AgentOptions> options,
    TimeProvider clock,
    ILogger<OutboxForwarder> logger) : BackgroundService
{
    private static readonly TimeSpan IdlePoll = TimeSpan.FromSeconds(5);
    private DateTimeOffset _lastPurge = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await outbox.InitializeAsync(stoppingToken);
        logger.LogInformation("Outbox forwarder started -> {Server}", options.Value.ServerBaseUrl);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await DrainOnceAsync(stoppingToken);
                await PurgeIfNeededAsync(stoppingToken);
                await signal.WaitAsync(IdlePoll, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                // The loop must never die - a crashed forwarder would silently stop delivery.
                logger.LogError(ex, "Forwarder iteration failed");
                await Task.Delay(IdlePoll, stoppingToken);
            }
        }
    }

    internal async Task DrainOnceAsync(CancellationToken ct)
    {
        while (true)
        {
            var batch = await outbox.GetDueAsync(options.Value.ForwardBatchSize, ct);
            if (batch.Count == 0) return;

            foreach (var item in batch)
            {
                var result = await server.SendAsync(item.Request, ct);
                switch (result.Outcome)
                {
                    case DeliveryOutcome.Delivered:
                        await outbox.MarkDeliveredAsync(item.IngestionId, ct);
                        logger.LogInformation("Delivered {IngestionId} (attempt {Attempt})", item.IngestionId, item.Attempts + 1);
                        break;

                    case DeliveryOutcome.Permanent:
                        await outbox.MarkDeadLetterAsync(item.IngestionId, result.Error!, ct);
                        logger.LogError("Event {IngestionId} rejected by server and moved to dead-letter: {Error}", item.IngestionId, result.Error);
                        break;

                    default:
                        var delay = Backoff(item.Attempts + 1);
                        await outbox.MarkFailedAsync(item.IngestionId, result.Error ?? "unknown", clock.GetUtcNow() + delay, ct);
                        logger.LogWarning("Server unavailable, {IngestionId} will be retried in {Delay}: {Error}", item.IngestionId, delay, result.Error);
                        // Server is down: stop hammering it with the rest of the batch; preserve FIFO order.
                        return;
                }
            }
        }
    }

    internal TimeSpan Backoff(int attempt)
    {
        // Cap first, then spread the delay over [80%, 100%] of it: the jitter still de-synchronises
        // retries at the cap, and the delay never exceeds MaxRetryDelay.
        var cappedSeconds = Math.Min(Math.Pow(2, Math.Min(attempt, 16)), options.Value.MaxRetryDelay.TotalSeconds);
        return TimeSpan.FromSeconds(cappedSeconds * (0.8 + Random.Shared.NextDouble() * 0.2));
    }

    private async Task PurgeIfNeededAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (now - _lastPurge < TimeSpan.FromHours(1)) return;
        _lastPurge = now;
        await outbox.PurgeDeliveredAsync(now - options.Value.DeliveredRetention, ct);
    }
}
