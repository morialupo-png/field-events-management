using System.Collections.Concurrent;
using FieldEvents.Application.Notifications;

namespace FieldEvents.Infrastructure.Notifications;

/// <summary>
/// Single-node presence tracking: userId -> set of live SignalR connection ids
/// (a user may have several tabs/devices; he is "online" while at least one is connected).
/// <para>Scale-out: replace with a Redis-backed implementation (same interface) together with the
/// SignalR Redis backplane / Azure SignalR Service.</para>
/// </summary>
public sealed class InMemoryPresenceTracker : IPresenceTracker
{
    private readonly ConcurrentDictionary<Guid, HashSet<string>> _connections = new();

    public bool UserConnected(Guid userId, string connectionId)
    {
        var set = _connections.GetOrAdd(userId, _ => []);
        lock (set)
        {
            set.Add(connectionId);
            return set.Count == 1;
        }
    }

    public bool UserDisconnected(Guid userId, string connectionId)
    {
        if (!_connections.TryGetValue(userId, out var set)) return false;
        lock (set)
        {
            set.Remove(connectionId);
            if (set.Count > 0) return false;
            _connections.TryRemove(new KeyValuePair<Guid, HashSet<string>>(userId, set));
            return true;
        }
    }

    public bool IsOnline(Guid userId) =>
        _connections.TryGetValue(userId, out var set) && LockedCount(set) > 0;

    public IReadOnlySet<Guid> OnlineUsers() =>
        _connections.Where(kv => LockedCount(kv.Value) > 0).Select(kv => kv.Key).ToHashSet();

    private static int LockedCount(HashSet<string> set) { lock (set) return set.Count; }
}
