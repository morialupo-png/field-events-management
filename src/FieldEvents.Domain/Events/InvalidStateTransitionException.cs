using FieldEvents.Domain.Common;

namespace FieldEvents.Domain.Events;

public sealed class InvalidStateTransitionException(EventStatus from, EventTrigger trigger)
    : DomainException($"Trigger '{trigger}' is not allowed when event is in state '{from}'.")
{
    public EventStatus From { get; } = from;
    public EventTrigger Trigger { get; } = trigger;
}
