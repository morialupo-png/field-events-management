using FieldEvents.Domain.Users;

namespace FieldEvents.Domain.Events;

/// <summary>
/// Role-based rules: which role may fire which trigger. Ownership rules (a technician may act
/// only on events assigned to him/her) are enforced inside <see cref="FieldEvent"/>.
/// The system itself (ingestion) never fires triggers - it only creates events in state New.
/// </summary>
public static class EventPermissions
{
    private static readonly HashSet<EventTrigger> DispatcherTriggers =
    [
        EventTrigger.Assign, EventTrigger.Transfer, EventTrigger.Unassign,
        EventTrigger.Cancel, EventTrigger.ResumeWork
    ];

    private static readonly HashSet<EventTrigger> TechnicianTriggers =
    [
        EventTrigger.Transfer, EventTrigger.StartWork, EventTrigger.RequestInfo,
        EventTrigger.ResumeWork, EventTrigger.Complete
    ];

    public static bool CanFire(UserRole role, EventTrigger trigger) => role switch
    {
        UserRole.Dispatcher => DispatcherTriggers.Contains(trigger),
        UserRole.Technician => TechnicianTriggers.Contains(trigger),
        _ => false
    };
}
