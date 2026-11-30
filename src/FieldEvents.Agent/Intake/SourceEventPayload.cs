namespace FieldEvents.Agent.Intake;

/// <summary>
/// Canonical inbound format accepted from sources. Sources with a different native format get a
/// small adapter (IEventSource / mapper) that converts to this shape - the rest of the pipeline is shared.
/// </summary>
public sealed record SourceEventPayload(
    string? ExternalId,
    string Title,
    string? Description,
    double? Latitude,
    double? Longitude,
    string? Priority,
    DateTimeOffset? OccurredAt);
