using FieldEvents.Domain.Common;
using FieldEvents.Domain.Events;
using FieldEvents.Domain.Users;

namespace FieldEvents.Domain.Tests;

public class FieldEventTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
    private static readonly Actor Dispatcher = new(Guid.NewGuid(), UserRole.Dispatcher);
    private static readonly Actor TechA = new(Guid.NewGuid(), UserRole.Technician);
    private static readonly Actor TechB = new(Guid.NewGuid(), UserRole.Technician);

    private static FieldEvent NewEvent() => FieldEvent.CreateFromSource(
        Guid.NewGuid(), "sensor-gateway", "ext-1", "Water leak", "Pipe burst", new GeoLocation(31.77, 35.21),
        EventPriority.High, T0, T0);

    [Fact]
    public void New_event_starts_in_New_with_initial_history_entry()
    {
        var e = NewEvent();
        Assert.Equal(EventStatus.New, e.Status);
        var h = Assert.Single(e.History);
        Assert.Null(h.FromStatus);
        Assert.Equal(EventStatus.New, h.ToStatus);
        Assert.Null(h.ChangedByUserId); // system
    }

    [Fact]
    public void Full_happy_path_records_every_transition_with_user_and_timestamp()
    {
        var e = NewEvent();
        e.Assign(TechA.UserId, Dispatcher, T0.AddMinutes(1));
        e.StartWork(TechA, T0.AddMinutes(2));
        e.RequestInfo(TechA, T0.AddMinutes(3), "Need access code");
        e.ResumeWork(Dispatcher, T0.AddMinutes(4));
        e.Complete(TechA, T0.AddMinutes(5));

        Assert.Equal(EventStatus.Completed, e.Status);
        Assert.True(e.IsTerminal);
        Assert.Equal(
            [EventStatus.New, EventStatus.Assigned, EventStatus.InProgress, EventStatus.WaitingForInfo, EventStatus.InProgress, EventStatus.Completed],
            e.History.Select(h => h.ToStatus));
        Assert.Equal([null, Dispatcher.UserId, TechA.UserId, TechA.UserId, Dispatcher.UserId, TechA.UserId], e.History.Select(h => h.ChangedByUserId));
        Assert.Equal(T0.AddMinutes(5), e.History.Last().ChangedAt);
    }

    [Fact]
    public void Illegal_transition_throws_and_leaves_state_and_history_unchanged()
    {
        var e = NewEvent();
        var stampBefore = e.ConcurrencyStamp;

        Assert.Throws<InvalidStateTransitionException>(() => e.ResumeWork(Dispatcher, T0)); // New -> ResumeWork is not defined
        Assert.Throws<ForbiddenActionException>(() => e.StartWork(TechA, T0)); // not assigned to TechA

        e.Assign(TechA.UserId, Dispatcher, T0);
        Assert.Throws<InvalidStateTransitionException>(() => e.Complete(TechA, T0)); // must start work first

        Assert.Equal(EventStatus.Assigned, e.Status);
        Assert.Equal(2, e.History.Count); // only New + the successful Assign
        Assert.NotEqual(stampBefore, e.ConcurrencyStamp); // changed once, by the successful Assign
    }

    [Fact]
    public void Closed_event_cannot_be_reopened_or_cancelled()
    {
        var e = NewEvent();
        e.Cancel(Dispatcher, T0, "False alarm");
        Assert.Throws<InvalidStateTransitionException>(() => e.Assign(TechA.UserId, Dispatcher, T0));
        Assert.Throws<InvalidStateTransitionException>(() => e.Cancel(Dispatcher, T0, "again"));
        Assert.Throws<DomainException>(() => e.ChangePriority(EventPriority.Low, Dispatcher, T0));
    }

    [Fact]
    public void Technician_cannot_assign_or_cancel()
    {
        var e = NewEvent();
        Assert.Throws<ForbiddenActionException>(() => e.Assign(TechA.UserId, TechA, T0));
        e.Assign(TechA.UserId, Dispatcher, T0);
        Assert.Throws<ForbiddenActionException>(() => e.Cancel(TechA, T0, "no"));
    }

    [Fact]
    public void Dispatcher_cannot_do_field_work()
    {
        var e = NewEvent();
        e.Assign(TechA.UserId, Dispatcher, T0);
        Assert.Throws<ForbiddenActionException>(() => e.StartWork(Dispatcher, T0));
    }

    [Fact]
    public void Technician_can_transfer_own_event_to_another_technician_and_loses_access()
    {
        var e = NewEvent();
        e.Assign(TechA.UserId, Dispatcher, T0);
        e.StartWork(TechA, T0);

        e.Transfer(TechB.UserId, TechA, T0.AddMinutes(1), "End of shift");

        Assert.Equal(EventStatus.Assigned, e.Status); // new technician must start work explicitly
        Assert.Equal(TechB.UserId, e.AssignedTechnicianId);
        Assert.Equal("End of shift", e.History.Last().Note);
        Assert.Throws<ForbiddenActionException>(() => e.StartWork(TechA, T0));
        e.StartWork(TechB, T0.AddMinutes(2));
    }

    [Fact]
    public void Transfer_to_same_technician_is_rejected()
    {
        var e = NewEvent();
        e.Assign(TechA.UserId, Dispatcher, T0);
        Assert.Throws<DomainException>(() => e.Transfer(TechA.UserId, Dispatcher, T0));
    }

    [Fact]
    public void Technician_cannot_comment_on_event_not_assigned_to_him()
    {
        var e = NewEvent();
        e.Assign(TechA.UserId, Dispatcher, T0);
        Assert.Throws<ForbiddenActionException>(() => e.AddComment(TechB, "hi", T0));
        var c = e.AddComment(TechA, "On my way", T0);
        Assert.Equal(TechA.UserId, c.AuthorUserId);
    }

    [Fact]
    public void Unassign_clears_technician()
    {
        var e = NewEvent();
        e.Assign(TechA.UserId, Dispatcher, T0);
        e.Unassign(Dispatcher, T0);
        Assert.Equal(EventStatus.New, e.Status);
        Assert.Null(e.AssignedTechnicianId);
    }

    [Theory]
    [InlineData(91, 0)]
    [InlineData(0, 181)]
    public void Invalid_coordinates_are_rejected(double lat, double lon) =>
        Assert.Throws<DomainException>(() => new GeoLocation(lat, lon));
}

public class EventPermissionsTests
{
    [Theory]
    [InlineData(UserRole.Dispatcher, EventTrigger.Assign, true)]
    [InlineData(UserRole.Dispatcher, EventTrigger.Cancel, true)]
    [InlineData(UserRole.Dispatcher, EventTrigger.Complete, false)]
    [InlineData(UserRole.Dispatcher, EventTrigger.StartWork, false)]
    [InlineData(UserRole.Technician, EventTrigger.StartWork, true)]
    [InlineData(UserRole.Technician, EventTrigger.Complete, true)]
    [InlineData(UserRole.Technician, EventTrigger.Transfer, true)]
    [InlineData(UserRole.Technician, EventTrigger.Assign, false)]
    [InlineData(UserRole.Technician, EventTrigger.Cancel, false)]
    public void Role_permissions(UserRole role, EventTrigger trigger, bool allowed) =>
        Assert.Equal(allowed, EventPermissions.CanFire(role, trigger));
}
