namespace FieldEvents.Application.Notifications;

/// <summary>Event types pushed to clients. The same names are used by SignalR and the Web Push payload.</summary>
public static class NotificationTypes
{
    public const string EventCreated = "EventCreated";
    public const string EventAssigned = "EventAssigned";
    public const string EventUnassigned = "EventUnassigned";
    public const string EventUpdated = "EventUpdated";
    public const string EventCommentAdded = "EventCommentAdded";
    public const string ClaimRequested = "ClaimRequested";
    public const string TechnicianPresenceChanged = "TechnicianPresenceChanged";
}

/// <summary>
/// A notification addressed to specific users. <see cref="Url"/> is the deep link opened when the
/// user clicks an OS-level push notification (browser closed scenario).
/// </summary>
public sealed record UserNotification(
    string Type,
    string Title,
    string Body,
    string Url,
    object Payload);
