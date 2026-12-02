using FieldEvents.Domain.Events;
using FieldEvents.Domain.Users;

namespace FieldEvents.Application.Abstractions;

/// <summary>
/// Narrow, use-case oriented persistence ports. The Application layer does not reference EF Core;
/// Infrastructure implements these on top of the DbContext.
/// </summary>
public interface IFieldEventRepository
{
    Task<FieldEvent?> GetAsync(Guid id, CancellationToken ct);
    Task<FieldEvent?> GetWithDetailsAsync(Guid id, CancellationToken ct);
    Task<FieldEvent?> FindByIngestionIdAsync(Guid ingestionId, CancellationToken ct);
    Task<FieldEvent?> FindBySourceEventAsync(string sourceId, string externalId, CancellationToken ct);
    Task<IReadOnlyList<FieldEvent>> ListActiveAsync(CancellationToken ct);
    Task<IReadOnlyList<FieldEvent>> ListForTechnicianAsync(Guid technicianId, CancellationToken ct);
    void Add(FieldEvent fieldEvent);
}

public interface IUserRepository
{
    Task<AppUser?> GetAsync(Guid id, CancellationToken ct);
    Task<AppUser?> FindByUserNameAsync(string userName, CancellationToken ct);
    Task<IReadOnlyList<AppUser>> ListByRoleAsync(UserRole role, CancellationToken ct);
    Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(IEnumerable<Guid> ids, CancellationToken ct);
}

public interface IPushSubscriptionRepository
{
    Task<IReadOnlyList<PushSubscription>> ListForUsersAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct);
    Task<PushSubscription?> FindByEndpointAsync(string endpoint, CancellationToken ct);
    void Add(PushSubscription subscription);
    void Remove(PushSubscription subscription);
}

public interface IUnitOfWork
{
    /// <exception cref="Common.ConcurrencyConflictException">The row was modified concurrently.</exception>
    /// <exception cref="Common.DuplicateKeyException">A unique constraint was violated.</exception>
    Task SaveChangesAsync(CancellationToken ct);
}
