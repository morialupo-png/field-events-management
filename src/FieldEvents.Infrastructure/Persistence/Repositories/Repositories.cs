using FieldEvents.Application.Abstractions;
using FieldEvents.Application.Common;
using FieldEvents.Domain.Events;
using FieldEvents.Domain.Users;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FieldEvents.Infrastructure.Persistence.Repositories;

internal sealed class FieldEventRepository(FieldEventsDbContext db) : IFieldEventRepository
{
    private static readonly EventStatus[] ActiveStatuses =
        [EventStatus.New, EventStatus.Assigned, EventStatus.InProgress, EventStatus.WaitingForInfo];

    public Task<FieldEvent?> GetAsync(Guid id, CancellationToken ct) =>
        db.Events.FirstOrDefaultAsync(e => e.Id == id, ct);

    public Task<FieldEvent?> GetWithDetailsAsync(Guid id, CancellationToken ct) =>
        db.Events.AsNoTracking().Include(e => e.History).Include(e => e.Comments).AsSplitQuery()
            .FirstOrDefaultAsync(e => e.Id == id, ct);

    public Task<FieldEvent?> FindByIngestionIdAsync(Guid ingestionId, CancellationToken ct) =>
        db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.IngestionId == ingestionId, ct);

    public Task<FieldEvent?> FindBySourceEventAsync(string sourceId, string externalId, CancellationToken ct) =>
        db.Events.AsNoTracking().FirstOrDefaultAsync(e => e.SourceId == sourceId && e.ExternalId == externalId, ct);

    public async Task<IReadOnlyList<FieldEvent>> ListActiveAsync(CancellationToken ct) =>
        await db.Events.AsNoTracking().Where(e => ActiveStatuses.Contains(e.Status))
            .OrderByDescending(e => e.Priority).ThenBy(e => e.CreatedAt).ToListAsync(ct);

    public async Task<IReadOnlyList<FieldEvent>> ListForTechnicianAsync(Guid technicianId, CancellationToken ct) =>
        await db.Events.AsNoTracking().Where(e => e.AssignedTechnicianId == technicianId && ActiveStatuses.Contains(e.Status))
            .OrderByDescending(e => e.Priority).ThenBy(e => e.CreatedAt).ToListAsync(ct);

    public void Add(FieldEvent fieldEvent) => db.Events.Add(fieldEvent);
}

internal sealed class UserRepository(FieldEventsDbContext db) : IUserRepository
{
    public Task<AppUser?> GetAsync(Guid id, CancellationToken ct) => db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);

    public Task<AppUser?> FindByUserNameAsync(string userName, CancellationToken ct) =>
        db.Users.FirstOrDefaultAsync(u => u.UserName == userName, ct);

    public async Task<IReadOnlyList<AppUser>> ListByRoleAsync(UserRole role, CancellationToken ct) =>
        await db.Users.AsNoTracking().Where(u => u.Role == role && u.IsActive).ToListAsync(ct);

    public async Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var set = ids.Distinct().ToArray();
        if (set.Length == 0) return new Dictionary<Guid, string>();
        return await db.Users.AsNoTracking().Where(u => set.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
    }
}

internal sealed class PushSubscriptionRepository(FieldEventsDbContext db) : IPushSubscriptionRepository
{
    public async Task<IReadOnlyList<PushSubscription>> ListForUsersAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct) =>
        await db.PushSubscriptions.Where(s => userIds.Contains(s.UserId)).ToListAsync(ct);

    public Task<PushSubscription?> FindByEndpointAsync(string endpoint, CancellationToken ct) =>
        db.PushSubscriptions.FirstOrDefaultAsync(s => s.Endpoint == endpoint, ct);

    public void Add(PushSubscription subscription) => db.PushSubscriptions.Add(subscription);
    public void Remove(PushSubscription subscription) => db.PushSubscriptions.Remove(subscription);
}

internal sealed class UnitOfWork(FieldEventsDbContext db) : IUnitOfWork
{
    public async Task SaveChangesAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyConflictException("The event was modified by another user. Reload and try again. " + ex.Message);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            throw new DuplicateKeyException("Unique constraint violated.", ex);
        }
    }

    private static bool IsUniqueViolation(DbUpdateException ex) => ex.InnerException switch
    {
        SqlException sql => sql.Number is 2601 or 2627,               // SQL Server unique index / PK
        SqliteException lite => lite.SqliteErrorCode == 19,            // SQLITE_CONSTRAINT
        _ => false
    };
}
