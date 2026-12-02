using FieldEvents.Application.Abstractions;
using FieldEvents.Domain.Users;
using Microsoft.Extensions.Logging;

namespace FieldEvents.Application.Notifications;

/// <summary>
/// Routing policy between the two notification channels. Business code calls this service and
/// never decides "SignalR or Push" itself.
/// <list type="bullet">
/// <item>Online users get the message via SignalR (instant UI update).</item>
/// <item>Offline users get a Web Push notification (OS notification, click => deep link).</item>
/// </list>
/// Notification failures never fail the business operation: the data is already committed
/// and the client re-syncs from the API on (re)connect.
/// </summary>
public sealed class NotificationService(
    IRealtimeNotifier realtime,
    IPushNotifier push,
    IPresenceTracker presence,
    IUserRepository users,
    ILogger<NotificationService> logger)
{
    public async Task NotifyDispatchersAsync(UserNotification notification, CancellationToken ct)
    {
        // Runs after the business transaction committed: a failure to even look up the recipients
        // must not turn a successful operation into a 500 (the client would retry an action that succeeded).
        IReadOnlyList<AppUser> dispatchers;
        try { dispatchers = await users.ListByRoleAsync(UserRole.Dispatcher, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Failed to resolve dispatcher recipients for {Type}", notification.Type);
            return;
        }
        await NotifyUsersAsync(dispatchers.Select(d => d.Id).ToArray(), notification, ct);
    }

    public async Task NotifyUsersAsync(IReadOnlyCollection<Guid> userIds, UserNotification notification, CancellationToken ct)
    {
        if (userIds.Count == 0) return;

        var online = userIds.Where(presence.IsOnline).ToArray();
        var offline = userIds.Except(online).ToArray();

        await SafeAsync(() => realtime.SendToUsersAsync(online, notification, ct), "realtime");
        await SafeAsync(() => push.SendToUsersAsync(offline, notification, ct), "push");
    }

    private async Task SafeAsync(Func<Task> send, string channel)
    {
        try { await send(); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Failed to deliver notification over {Channel} channel", channel);
        }
    }
}
