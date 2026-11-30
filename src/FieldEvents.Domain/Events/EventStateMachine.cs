using System.Collections.Frozen;

namespace FieldEvents.Domain.Events;

/// <summary>
/// Explicit, table-driven state machine for <see cref="FieldEvent"/>.
/// <para>
/// Design notes:
/// * The table is the single source of truth - anything not listed is forbidden (deny by default).
/// * It is pure (no I/O, no time, no users) so it is trivially unit-testable.
/// * Who may fire a trigger is a separate concern - see <see cref="EventPermissions"/>.
/// </para>
/// </summary>
public static class EventStateMachine
{
    private static readonly FrozenDictionary<(EventStatus From, EventTrigger Trigger), EventStatus> Transitions =
        new Dictionary<(EventStatus, EventTrigger), EventStatus>
        {
            [(EventStatus.New, EventTrigger.Assign)] = EventStatus.Assigned,
            [(EventStatus.New, EventTrigger.Cancel)] = EventStatus.Cancelled,

            [(EventStatus.Assigned, EventTrigger.Transfer)] = EventStatus.Assigned,
            [(EventStatus.Assigned, EventTrigger.Unassign)] = EventStatus.New,
            [(EventStatus.Assigned, EventTrigger.StartWork)] = EventStatus.InProgress,
            [(EventStatus.Assigned, EventTrigger.Cancel)] = EventStatus.Cancelled,

            [(EventStatus.InProgress, EventTrigger.Transfer)] = EventStatus.Assigned,
            [(EventStatus.InProgress, EventTrigger.RequestInfo)] = EventStatus.WaitingForInfo,
            [(EventStatus.InProgress, EventTrigger.Complete)] = EventStatus.Completed,
            [(EventStatus.InProgress, EventTrigger.Cancel)] = EventStatus.Cancelled,

            [(EventStatus.WaitingForInfo, EventTrigger.ResumeWork)] = EventStatus.InProgress,
            [(EventStatus.WaitingForInfo, EventTrigger.Transfer)] = EventStatus.Assigned,
            [(EventStatus.WaitingForInfo, EventTrigger.Cancel)] = EventStatus.Cancelled,

            // Completed and Cancelled are terminal: no outgoing transitions.
        }.ToFrozenDictionary();

    public static bool CanFire(EventStatus from, EventTrigger trigger) =>
        Transitions.ContainsKey((from, trigger));

    /// <summary>Returns the target state or throws <see cref="InvalidStateTransitionException"/>.</summary>
    public static EventStatus Fire(EventStatus from, EventTrigger trigger) =>
        Transitions.TryGetValue((from, trigger), out var to)
            ? to
            : throw new InvalidStateTransitionException(from, trigger);

    public static IReadOnlyList<EventTrigger> PermittedTriggers(EventStatus from) =>
        Transitions.Keys.Where(k => k.From == from).Select(k => k.Trigger).ToList();

    public static bool IsTerminal(EventStatus status) => PermittedTriggers(status).Count == 0;

    /// <summary>Exposed for documentation / diagram generation and tests.</summary>
    public static IEnumerable<(EventStatus From, EventTrigger Trigger, EventStatus To)> AllTransitions() =>
        Transitions.Select(t => (t.Key.From, t.Key.Trigger, t.Value));
}
