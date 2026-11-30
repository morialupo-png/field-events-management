namespace FieldEvents.Domain.Events;

/// <summary>Lifecycle states of a field event. Persisted as string for readability in SQL.</summary>
public enum EventStatus
{
    /// <summary>Received from a source, not yet assigned to anyone.</summary>
    New = 0,
    /// <summary>Assigned to a technician who has not started working on it yet.</summary>
    Assigned = 1,
    /// <summary>The technician is actively handling the event.</summary>
    InProgress = 2,
    /// <summary>Handling is paused until more information arrives (from dispatcher/customer).</summary>
    WaitingForInfo = 3,
    /// <summary>Terminal: handled successfully.</summary>
    Completed = 4,
    /// <summary>Terminal: cancelled (duplicate, false alarm, etc.).</summary>
    Cancelled = 5
}
