namespace FieldEvents.Domain.Events;

/// <summary>Immutable audit record of a single state transition (append-only).</summary>
public class EventStatusChange
{
    private EventStatusChange() { } // EF

    internal EventStatusChange(Guid eventId, EventStatus? from, EventStatus to, EventTrigger? trigger,
        Guid? changedByUserId, DateTimeOffset changedAt, Guid? assignedTechnicianId, string? note)
    {
        Id = Guid.NewGuid();
        EventId = eventId;
        FromStatus = from;
        ToStatus = to;
        Trigger = trigger;
        ChangedByUserId = changedByUserId;
        ChangedAt = changedAt;
        AssignedTechnicianId = assignedTechnicianId;
        Note = note;
    }

    public Guid Id { get; private set; }
    public Guid EventId { get; private set; }
    public EventStatus? FromStatus { get; private set; }
    public EventStatus ToStatus { get; private set; }
    public EventTrigger? Trigger { get; private set; }
    /// <summary>Null = the system (event ingested from a source).</summary>
    public Guid? ChangedByUserId { get; private set; }
    public DateTimeOffset ChangedAt { get; private set; }
    public Guid? AssignedTechnicianId { get; private set; }
    public string? Note { get; private set; }
}
