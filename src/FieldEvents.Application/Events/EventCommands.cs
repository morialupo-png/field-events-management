using FieldEvents.Application.Abstractions;
using FieldEvents.Application.Common;
using FieldEvents.Application.Notifications;
using FieldEvents.Domain.Common;
using FieldEvents.Domain.Events;
using FieldEvents.Domain.Users;
using Microsoft.Extensions.Logging;

namespace FieldEvents.Application.Events;

/// <summary>
/// Write side for dispatcher / technician actions. The pattern for every command is identical:
/// load aggregate -> invoke domain method (rules + state machine + audit) -> commit -> notify.
/// <para>SKELETON NOTE: the E2E flow required by the assignment is ingestion; these commands are
/// implemented on top of the fully-tested domain model, but their UI is intentionally minimal.</para>
/// </summary>
public sealed class EventCommands(
    IFieldEventRepository events,
    IUserRepository users,
    IUnitOfWork uow,
    ICurrentUser currentUser,
    NotificationService notifications,
    TimeProvider clock,
    ILogger<EventCommands> logger)
{
    public async Task AssignAsync(Guid eventId, Guid technicianId, CancellationToken ct)
    {
        await EnsureTechnicianExistsAsync(technicianId, ct);
        var e = await LoadAsync(eventId, ct);
        e.Assign(technicianId, currentUser.AsActor(), clock.GetUtcNow());
        await uow.SaveChangesAsync(ct);

        // Assignment must reach the technician even if offline - NotificationService falls back to Web Push.
        await notifications.NotifyUsersAsync([technicianId], new UserNotification(
            NotificationTypes.EventAssigned, $"הוקצה לך אירוע: {e.Title}", $"עדיפות: {HebrewLabels.Of(e.Priority)}",
            $"/technician/events/{e.Id}", new { eventId = e.Id }), ct);
        await NotifyDispatchersUpdatedAsync(e, ct);
    }

    /// <summary>Transfer between technicians - both the previous and the new technician are notified.</summary>
    public async Task TransferAsync(Guid eventId, Guid toTechnicianId, string? note, CancellationToken ct)
    {
        await EnsureTechnicianExistsAsync(toTechnicianId, ct);
        var e = await LoadAsync(eventId, ct);
        var previous = e.AssignedTechnicianId;
        e.Transfer(toTechnicianId, currentUser.AsActor(), clock.GetUtcNow(), note);
        await uow.SaveChangesAsync(ct);

        await notifications.NotifyUsersAsync([toTechnicianId], new UserNotification(
            NotificationTypes.EventAssigned, $"הועבר אליך אירוע: {e.Title}", note ?? "", $"/technician/events/{e.Id}", new { eventId = e.Id }), ct);
        if (previous is { } prev)
            await notifications.NotifyUsersAsync([prev], new UserNotification(
                NotificationTypes.EventUnassigned, $"האירוע הועבר לטכנאי אחר: {e.Title}", "", "/technician", new { eventId = e.Id }), ct);
        await NotifyDispatchersUpdatedAsync(e, ct);
    }

    /// <summary>Generic transition endpoint for triggers that need no extra data (StartWork, Complete, ...).</summary>
    public async Task FireAsync(Guid eventId, EventTrigger trigger, string? note, CancellationToken ct)
    {
        var e = await LoadAsync(eventId, ct);
        var technicianBefore = e.AssignedTechnicianId;
        var actor = currentUser.AsActor();
        var now = clock.GetUtcNow();

        switch (trigger)
        {
            case EventTrigger.StartWork: e.StartWork(actor, now); break;
            case EventTrigger.RequestInfo: e.RequestInfo(actor, now, note ?? ""); break;
            case EventTrigger.ResumeWork: e.ResumeWork(actor, now); break;
            case EventTrigger.Complete: e.Complete(actor, now, note); break;
            case EventTrigger.Cancel: e.Cancel(actor, now, note ?? ""); break;
            case EventTrigger.Unassign: e.Unassign(actor, now); break;
            default: throw new DomainException($"Use the dedicated endpoint for '{trigger}'.");
        }

        await uow.SaveChangesAsync(ct);
        await NotifyDispatchersUpdatedAsync(e, ct, technicianBefore);
    }

    public async Task ChangePriorityAsync(Guid eventId, EventPriority priority, CancellationToken ct)
    {
        var e = await LoadAsync(eventId, ct);
        var technicianBefore = e.AssignedTechnicianId;
        e.ChangePriority(priority, currentUser.AsActor(), clock.GetUtcNow());
        await uow.SaveChangesAsync(ct);
        await NotifyDispatchersUpdatedAsync(e, ct, technicianBefore);
    }

    /// <summary>Technician sends a note/update to the dispatchers about an active event.</summary>
    public async Task AddCommentAsync(Guid eventId, string text, CancellationToken ct)
    {
        var e = await LoadAsync(eventId, ct);
        e.AddComment(currentUser.AsActor(), text, clock.GetUtcNow());
        await uow.SaveChangesAsync(ct);
        await notifications.NotifyDispatchersAsync(new UserNotification(
            NotificationTypes.EventCommentAdded, $"עדכון מטכנאי: {e.Title}", text, $"/dispatcher/events/{e.Id}", new { eventId = e.Id }), ct);
    }

    /// <summary>
    /// STUB: a technician asks to take an unassigned event. The request is forwarded to the
    /// dispatchers, who approve it by assigning (keeps the dispatcher as the single owner of assignment).
    /// A ClaimRequests table + approval flow would be added in a later iteration.
    /// </summary>
    public async Task RequestClaimAsync(Guid eventId, CancellationToken ct)
    {
        if (currentUser.Role != UserRole.Technician) throw new ForbiddenActionException("Only technicians can request to claim an event.");
        var e = await LoadAsync(eventId, ct);
        if (e.Status != EventStatus.New) throw new DomainException("Only unassigned events can be claimed.");
        await notifications.NotifyDispatchersAsync(new UserNotification(
            NotificationTypes.ClaimRequested, $"בקשת שיוך לאירוע: {e.Title}", "", $"/dispatcher/events/{e.Id}",
            new { eventId = e.Id, technicianId = currentUser.UserId }), ct);
    }

    private async Task<FieldEvent> LoadAsync(Guid id, CancellationToken ct) =>
        await events.GetAsync(id, ct) ?? throw new NotFoundException("Event", id);

    private async Task EnsureTechnicianExistsAsync(Guid id, CancellationToken ct)
    {
        var u = await users.GetAsync(id, ct);
        if (u is not { Role: UserRole.Technician, IsActive: true }) throw new DomainException("Target user is not an active technician.");
    }

    /// <param name="technicianBefore">
    /// The technician the event was assigned to before the action. When someone else (the
    /// dispatcher) changed it, that technician is told too: removed from the event (unassign /
    /// cancel / close) or the event changed (status / priority), so their screen is not left stale.
    /// </param>
    private async Task NotifyDispatchersUpdatedAsync(FieldEvent e, CancellationToken ct, Guid? technicianBefore = null)
    {
        var notifyTechnician = technicianBefore is { } tb && tb != currentUser.UserId;
        var technicianLost = e.AssignedTechnicianId != technicianBefore || e.Status is EventStatus.Cancelled or EventStatus.Completed;
        if (notifyTechnician && technicianLost)
        {
            var title = e.Status == EventStatus.Cancelled ? $"האירוע בוטל: {e.Title}"
                : e.Status == EventStatus.Completed ? $"האירוע נסגר: {e.Title}"
                : $"ההקצאה הוסרה: {e.Title}";
            await notifications.NotifyUsersAsync([technicianBefore!.Value], new UserNotification(
                NotificationTypes.EventUnassigned, title, "", "/technician", new { eventId = e.Id }), ct);
        }

        // Runs after the commit: a failure here (e.g. the name lookup) must not turn a saved
        // action into an error for the user. It is logged; screens reload from the API anyway.
        IReadOnlyDictionary<Guid, string> names;
        try { names = await users.GetDisplayNamesAsync(e.AssignedTechnicianId is { } t ? [t] : [], ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Failed to build the update notification for event {EventId}", e.Id);
            return;
        }
        // Updates are informational for dispatchers - realtime only would also be acceptable;
        // routing is centralised in NotificationService either way.
        await notifications.NotifyDispatchersAsync(new UserNotification(
            NotificationTypes.EventUpdated, $"עדכון אירוע: {e.Title}", $"סטטוס: {HebrewLabels.Of(e.Status)}", $"/dispatcher/events/{e.Id}",
            e.ToSummary(names)), ct);

        if (notifyTechnician && !technicianLost)
            await notifications.NotifyUsersAsync([technicianBefore!.Value], new UserNotification(
                NotificationTypes.EventUpdated, $"עדכון אירוע: {e.Title}", $"סטטוס: {HebrewLabels.Of(e.Status)} | עדיפות: {HebrewLabels.Of(e.Priority)}",
                $"/technician/events/{e.Id}", e.ToSummary(names)), ct);
    }
}
