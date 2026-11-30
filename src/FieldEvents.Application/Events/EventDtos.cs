using FieldEvents.Domain.Events;

namespace FieldEvents.Application.Events;

public sealed record EventSummaryDto(
    Guid Id,
    string Title,
    string? Description,
    string SourceId,
    string Status,
    string Priority,
    double? Latitude,
    double? Longitude,
    Guid? AssignedTechnicianId,
    string? AssignedTechnicianName,
    DateTimeOffset OccurredAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<string> PermittedTriggers);

public sealed record StatusChangeDto(
    string? FromStatus, string ToStatus, string? Trigger, Guid? ChangedByUserId, string ChangedBy,
    DateTimeOffset ChangedAt, string? Note);

public sealed record CommentDto(Guid Id, Guid AuthorUserId, string AuthorName, string Text, DateTimeOffset CreatedAt);

public sealed record EventDetailsDto(EventSummaryDto Event, IReadOnlyList<StatusChangeDto> History, IReadOnlyList<CommentDto> Comments);

internal static class EventMapping
{
    public static EventSummaryDto ToSummary(this FieldEvent e, IReadOnlyDictionary<Guid, string> names) => new(
        e.Id, e.Title, e.Description, e.SourceId, e.Status.ToString(), e.Priority.ToString(),
        e.Latitude, e.Longitude, e.AssignedTechnicianId,
        e.AssignedTechnicianId is { } t && names.TryGetValue(t, out var n) ? n : null,
        e.OccurredAt, e.CreatedAt, e.UpdatedAt,
        EventStateMachine.PermittedTriggers(e.Status).Select(x => x.ToString()).ToList());
}
