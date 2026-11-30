using FieldEvents.Domain.Events;

namespace FieldEvents.Domain.Tests;

public class EventStateMachineTests
{
    public static TheoryData<EventStatus, EventTrigger, EventStatus> ValidTransitions => new()
    {
        { EventStatus.New, EventTrigger.Assign, EventStatus.Assigned },
        { EventStatus.New, EventTrigger.Cancel, EventStatus.Cancelled },
        { EventStatus.Assigned, EventTrigger.StartWork, EventStatus.InProgress },
        { EventStatus.Assigned, EventTrigger.Transfer, EventStatus.Assigned },
        { EventStatus.Assigned, EventTrigger.Unassign, EventStatus.New },
        { EventStatus.Assigned, EventTrigger.Cancel, EventStatus.Cancelled },
        { EventStatus.InProgress, EventTrigger.RequestInfo, EventStatus.WaitingForInfo },
        { EventStatus.InProgress, EventTrigger.Complete, EventStatus.Completed },
        { EventStatus.InProgress, EventTrigger.Transfer, EventStatus.Assigned },
        { EventStatus.InProgress, EventTrigger.Cancel, EventStatus.Cancelled },
        { EventStatus.WaitingForInfo, EventTrigger.ResumeWork, EventStatus.InProgress },
        { EventStatus.WaitingForInfo, EventTrigger.Transfer, EventStatus.Assigned },
        { EventStatus.WaitingForInfo, EventTrigger.Cancel, EventStatus.Cancelled },
    };

    [Theory]
    [MemberData(nameof(ValidTransitions))]
    public void Fire_valid_transition_returns_expected_state(EventStatus from, EventTrigger trigger, EventStatus expected)
    {
        Assert.True(EventStateMachine.CanFire(from, trigger));
        Assert.Equal(expected, EventStateMachine.Fire(from, trigger));
    }

    [Fact]
    public void Transition_table_contains_exactly_the_documented_transitions()
    {
        // Guards against someone silently adding a transition without updating docs/tests.
        var documented = ValidTransitions.Select(r => ((EventStatus)r[0], (EventTrigger)r[1], (EventStatus)r[2])).ToHashSet();
        var actual = EventStateMachine.AllTransitions().ToHashSet();
        Assert.Equal(documented, actual);
    }

    [Fact]
    public void Every_combination_not_in_the_table_is_rejected()
    {
        var allowed = EventStateMachine.AllTransitions().Select(t => (t.From, t.Trigger)).ToHashSet();

        foreach (var from in Enum.GetValues<EventStatus>())
        foreach (var trigger in Enum.GetValues<EventTrigger>())
        {
            if (allowed.Contains((from, trigger))) continue;
            Assert.False(EventStateMachine.CanFire(from, trigger));
            var ex = Assert.Throws<InvalidStateTransitionException>(() => EventStateMachine.Fire(from, trigger));
            Assert.Equal(from, ex.From);
            Assert.Equal(trigger, ex.Trigger);
        }
    }

    [Theory]
    [InlineData(EventStatus.Completed)]
    [InlineData(EventStatus.Cancelled)]
    public void Terminal_states_have_no_outgoing_transitions(EventStatus status)
    {
        Assert.True(EventStateMachine.IsTerminal(status));
        Assert.Empty(EventStateMachine.PermittedTriggers(status));
    }

    [Theory]
    [InlineData(EventStatus.New, EventStatus.Completed)]
    [InlineData(EventStatus.New, EventStatus.InProgress)]
    [InlineData(EventStatus.Assigned, EventStatus.Completed)]
    public void Cannot_skip_lifecycle_steps(EventStatus from, EventStatus forbiddenTarget)
    {
        var reachable = EventStateMachine.PermittedTriggers(from).Select(t => EventStateMachine.Fire(from, t));
        Assert.DoesNotContain(forbiddenTarget, reachable);
    }

    [Fact]
    public void Every_non_terminal_state_can_reach_a_terminal_state()
    {
        foreach (var start in Enum.GetValues<EventStatus>().Where(s => !EventStateMachine.IsTerminal(s)))
        {
            var visited = new HashSet<EventStatus>();
            var queue = new Queue<EventStatus>([start]);
            var reachesTerminal = false;
            while (queue.TryDequeue(out var s))
            {
                if (!visited.Add(s)) continue;
                if (EventStateMachine.IsTerminal(s)) { reachesTerminal = true; break; }
                foreach (var t in EventStateMachine.PermittedTriggers(s)) queue.Enqueue(EventStateMachine.Fire(s, t));
            }
            Assert.True(reachesTerminal, $"{start} has no path to a terminal state");
        }
    }
}
