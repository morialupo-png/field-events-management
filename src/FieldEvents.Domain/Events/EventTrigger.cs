namespace FieldEvents.Domain.Events;

/// <summary>
/// Actions that move an event between states. The state machine is defined in terms of
/// triggers (not "set status to X") so that every transition has a business meaning.
/// </summary>
public enum EventTrigger
{
    Assign,
    Transfer,
    Unassign,
    StartWork,
    RequestInfo,
    ResumeWork,
    Complete,
    Cancel
}
