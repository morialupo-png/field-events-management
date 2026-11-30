using FieldEvents.Api.Auth;
using FieldEvents.Application.Notifications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace FieldEvents.Api.Realtime;

/// <summary>
/// Server -> client channel for connected users. The hub is intentionally "push only":
/// all commands go through the REST API (single place for validation, authorization and audit).
/// Connection lifetime drives presence: this is how the server knows a user is "online".
/// </summary>
[Authorize(Policy = Policies.AnyUser)]
public sealed class NotificationsHub(IPresenceTracker presence) : Hub
{
    public const string Path = "/hubs/notifications";
    public const string DispatchersGroup = "dispatchers";
    public const string ClientMethod = "notification";

    public override async Task OnConnectedAsync()
    {
        var (userId, role) = Identify();
        if (role == Roles.Dispatcher)
            await Groups.AddToGroupAsync(Context.ConnectionId, DispatchersGroup);

        if (presence.UserConnected(userId, Context.ConnectionId) && role == Roles.Technician)
            await BroadcastPresenceAsync(userId, isOnline: true);

        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var (userId, role) = Identify();
        if (presence.UserDisconnected(userId, Context.ConnectionId) && role == Roles.Technician)
            await BroadcastPresenceAsync(userId, isOnline: false);
        await base.OnDisconnectedAsync(exception);
    }

    private Task BroadcastPresenceAsync(Guid technicianId, bool isOnline) =>
        Clients.Group(DispatchersGroup).SendAsync(ClientMethod, new UserNotification(
            NotificationTypes.TechnicianPresenceChanged, "", "", "", new { technicianId, isOnline }));

    private (Guid UserId, string Role) Identify() =>
        (Guid.Parse(Context.User!.FindFirst("sub")!.Value), Context.User!.FindFirst("role")!.Value);
}

/// <summary>Maps SignalR "users" to our JWT subject claim, so Clients.User(id) targets all of a user's connections.</summary>
public sealed class SubClaimUserIdProvider : IUserIdProvider
{
    public string? GetUserId(HubConnectionContext connection) => connection.User?.FindFirst("sub")?.Value;
}
