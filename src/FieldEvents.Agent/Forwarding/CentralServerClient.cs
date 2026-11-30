using System.Net;
using System.Net.Http.Json;
using FieldEvents.Contracts;

namespace FieldEvents.Agent.Forwarding;

public enum DeliveryOutcome
{
    /// <summary>Stored on the server (new or duplicate).</summary>
    Delivered,
    /// <summary>Network error / 5xx / 429 / 401 - retry later.</summary>
    Transient,
    /// <summary>Server rejected the content (400/422) - retrying would not help.</summary>
    Permanent
}

public sealed record DeliveryResult(DeliveryOutcome Outcome, string? Error = null);

/// <summary>Agent -> central server over HTTPS. Auth headers are attached by the configured HttpClient.</summary>
public sealed class CentralServerClient(HttpClient http, ILogger<CentralServerClient> logger)
{
    public async Task<DeliveryResult> SendAsync(IngestEventRequest request, CancellationToken ct)
    {
        try
        {
            using var response = await http.PostAsJsonAsync("api/v1/ingest/events", request, ct);
            if (response.IsSuccessStatusCode) return new(DeliveryOutcome.Delivered);

            var body = await response.Content.ReadAsStringAsync(ct);
            var error = $"HTTP {(int)response.StatusCode}: {body}";
            return response.StatusCode switch
            {
                HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity => new(DeliveryOutcome.Permanent, error),
                // 401/403 = misconfigured/rotated key: keep the data and alert, an operator will fix the key.
                _ => new(DeliveryOutcome.Transient, error)
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogDebug(ex, "Server unreachable");
            return new(DeliveryOutcome.Transient, ex.Message);
        }
    }
}
