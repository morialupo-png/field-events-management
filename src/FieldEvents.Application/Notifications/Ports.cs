namespace FieldEvents.Application.Notifications;

/// <summary>Channel 1: real-time delivery to users that currently have an open, connected client.</summary>
public interface IRealtimeNotifier
{
    Task SendToUsersAsync(IReadOnlyCollection<Guid> userIds, UserNotification notification, CancellationToken ct);
}

/// <summary>Channel 2: OS-level push (Web Push / VAPID) - reaches users whose browser is closed.</summary>
public interface IPushNotifier
{
    Task SendToUsersAsync(IReadOnlyCollection<Guid> userIds, UserNotification notification, CancellationToken ct);
}

/// <summary>
/// Tracks which users have at least one live real-time connection. This is how the server knows
/// in which "mode" a user is: connected => SignalR, not connected => Web Push.
/// </summary>
public interface IPresenceTracker
{
    /// <returns>true when this was the user's first connection (user became online).</returns>
    bool UserConnected(Guid userId, string connectionId);
    /// <returns>true when this was the user's last connection (user became offline).</returns>
    bool UserDisconnected(Guid userId, string connectionId);
    bool IsOnline(Guid userId);
    IReadOnlySet<Guid> OnlineUsers();
}
