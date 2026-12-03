using FieldEvents.Application.Abstractions;
using FieldEvents.Application.Common;
using FieldEvents.Application.Events;
using FieldEvents.Application.Notifications;
using FieldEvents.Contracts;
using FieldEvents.Domain.Common;
using FieldEvents.Domain.Events;
using Microsoft.Extensions.Logging;

namespace FieldEvents.Application.Ingestion;

/// <summary>
/// The E2E flow (server side): Agent -> validate -> idempotency check -> persist -> notify dispatchers.
/// <para>
/// Idempotency: the Agent retries until it gets a success response, so the same IngestionId may
/// arrive more than once (e.g. the response was lost). We return the existing event instead of
/// creating a duplicate. A unique index on IngestionId protects against the concurrent race.
/// </para>
/// </summary>
public sealed class IngestEventHandler(
    IFieldEventRepository events,
    IUnitOfWork uow,
    NotificationService notifications,
    TimeProvider clock,
    ILogger<IngestEventHandler> logger)
{
    public async Task<IngestEventResponse> HandleAsync(IngestEventRequest request, string agentId, CancellationToken ct)
    {
        var existing = await FindExistingAsync(request, ct);
        if (existing is not null)
        {
            logger.LogInformation("Duplicate ingestion {IngestionId} from agent {AgentId} ignored", request.IngestionId, agentId);
            return new IngestEventResponse(existing.Id, Duplicate: true);
        }

        var priority = ParsePriority(request.Priority);
        var location = request is { Latitude: { } lat, Longitude: { } lon } ? new GeoLocation(lat, lon) : null;

        var fieldEvent = FieldEvent.CreateFromSource(
            request.IngestionId, request.SourceId, request.ExternalId, request.Title, request.Description,
            location, priority, request.OccurredAt, clock.GetUtcNow());

        events.Add(fieldEvent);
        try
        {
            await uow.SaveChangesAsync(ct);
        }
        catch (DuplicateKeyException)
        {
            // Lost the race with a concurrent retry of the same message - treat as duplicate.
            var winner = await FindExistingAsync(request, ct)
                         ?? throw new InvalidOperationException("Duplicate key but event not found.");
            return new IngestEventResponse(winner.Id, Duplicate: true);
        }

        logger.LogInformation("Event {EventId} ingested from {SourceId} via agent {AgentId}", fieldEvent.Id, request.SourceId, agentId);

        // Notify only after the commit - we never announce something that is not persisted.
        var summary = fieldEvent.ToSummary(new Dictionary<Guid, string>());
        await notifications.NotifyDispatchersAsync(new UserNotification(
            NotificationTypes.EventCreated,
            Title: $"אירוע חדש: {fieldEvent.Title}",
            Body: $"מקור: {fieldEvent.SourceId} | עדיפות: {HebrewLabels.Of(fieldEvent.Priority)}",
            Url: $"/dispatcher/events/{fieldEvent.Id}",
            Payload: summary), ct);

        return new IngestEventResponse(fieldEvent.Id, Duplicate: false);
    }

    /// <summary>
    /// Duplicate = same IngestionId (Agent retry) OR same SourceId + ExternalId (source re-sent the event,
    /// e.g. after the Agent lost its local disk and generated a new IngestionId). The source id comes from
    /// the Agent's authenticated source, never from free text typed by the source.
    /// </summary>
    private async Task<FieldEvent?> FindExistingAsync(IngestEventRequest request, CancellationToken ct) =>
        await events.FindByIngestionIdAsync(request.IngestionId, ct)
        ?? (string.IsNullOrWhiteSpace(request.ExternalId) ? null
            : await events.FindBySourceEventAsync(request.SourceId, request.ExternalId, ct));

    private static EventPriority ParsePriority(string? value) =>
        string.IsNullOrWhiteSpace(value) ? EventPriority.Normal
        : Enum.TryParse<EventPriority>(value, ignoreCase: true, out var p) && Enum.IsDefined(p) ? p
        : throw new DomainException($"Unknown priority '{value}'.");
}
