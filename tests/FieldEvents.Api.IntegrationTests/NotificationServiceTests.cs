using FieldEvents.Application.Abstractions;
using FieldEvents.Application.Notifications;
using FieldEvents.Domain.Users;
using Microsoft.Extensions.Logging.Abstractions;

namespace FieldEvents.Api.IntegrationTests;

/// <summary>Notifications run after commit: no failure in them may fail the business operation.</summary>
public class NotificationServiceTests
{
    [Fact]
    public async Task Failure_to_resolve_recipients_does_not_throw()
    {
        var sut = new NotificationService(new ThrowingRealtime(), new ThrowingPush(), new AllOnline(),
            new FailingUsers(), NullLogger<NotificationService>.Instance);

        await sut.NotifyDispatchersAsync(new UserNotification("EventCreated", "t", "b", "/x", new { }), CancellationToken.None);
    }

    [Fact]
    public async Task Failure_of_both_channels_does_not_throw()
    {
        var sut = new NotificationService(new ThrowingRealtime(), new ThrowingPush(), new AllOnline(),
            new FailingUsers(), NullLogger<NotificationService>.Instance);

        await sut.NotifyUsersAsync([Guid.NewGuid()], new UserNotification("EventAssigned", "t", "b", "/x", new { }), CancellationToken.None);
    }

    private sealed class FailingUsers : IUserRepository
    {
        public Task<AppUser?> GetAsync(Guid id, CancellationToken ct) => throw new InvalidOperationException("db down");
        public Task<AppUser?> FindByUserNameAsync(string userName, CancellationToken ct) => throw new InvalidOperationException("db down");
        public Task<IReadOnlyList<AppUser>> ListByRoleAsync(UserRole role, CancellationToken ct) => throw new InvalidOperationException("db down");
        public Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(IEnumerable<Guid> ids, CancellationToken ct) => throw new InvalidOperationException("db down");
    }
    private sealed class ThrowingRealtime : IRealtimeNotifier
    {
        public Task SendToUsersAsync(IReadOnlyCollection<Guid> userIds, UserNotification n, CancellationToken ct) => throw new InvalidOperationException("hub down");
    }
    private sealed class ThrowingPush : IPushNotifier
    {
        public Task SendToUsersAsync(IReadOnlyCollection<Guid> userIds, UserNotification n, CancellationToken ct) => throw new InvalidOperationException("push down");
    }
    private sealed class AllOnline : IPresenceTracker
    {
        public bool UserConnected(Guid userId, string connectionId) => true;
        public bool UserDisconnected(Guid userId, string connectionId) => true;
        public bool IsOnline(Guid userId) => true;
        public IReadOnlySet<Guid> OnlineUsers() => new HashSet<Guid>();
    }
}
