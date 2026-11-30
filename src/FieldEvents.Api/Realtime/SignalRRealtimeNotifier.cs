using FieldEvents.Application.Notifications;
using Microsoft.AspNetCore.SignalR;

namespace FieldEvents.Api.Realtime;

public sealed class SignalRRealtimeNotifier(IHubContext<NotificationsHub> hub) : IRealtimeNotifier
{
    public Task SendToUsersAsync(IReadOnlyCollection<Guid> userIds, UserNotification notification, CancellationToken ct) =>
        userIds.Count == 0
            ? Task.CompletedTask
            : hub.Clients.Users(userIds.Select(u => u.ToString()).ToList()).SendAsync(NotificationsHub.ClientMethod, notification, ct);
}
