using FieldEvents.Application.Abstractions;
using FieldEvents.Application.Notifications;
using FieldEvents.Domain.Users;

namespace FieldEvents.Application.Technicians;

public sealed record TechnicianStatusDto(Guid Id, string DisplayName, bool IsOnline, int ActiveEventCount);

/// <summary>What a technician needs to pick a transfer target: no workload data of other technicians.</summary>
public sealed record TransferTargetDto(Guid Id, string DisplayName, bool IsOnline);

/// <summary>Dispatcher dashboard: all technicians + live connection status + workload.</summary>
public sealed class TechnicianQueries(IUserRepository users, IFieldEventRepository events, IPresenceTracker presence)
{
    public async Task<IReadOnlyList<TechnicianStatusDto>> ListAsync(CancellationToken ct)
    {
        var techs = await users.ListByRoleAsync(UserRole.Technician, ct);
        var active = await events.ListActiveAsync(ct);
        var counts = active.Where(e => e.AssignedTechnicianId is not null)
            .GroupBy(e => e.AssignedTechnicianId!.Value).ToDictionary(g => g.Key, g => g.Count());

        return techs.Select(t => new TechnicianStatusDto(t.Id, t.DisplayName, presence.IsOnline(t.Id), counts.GetValueOrDefault(t.Id)))
            .OrderByDescending(t => t.IsOnline).ThenBy(t => t.DisplayName).ToList();
    }

    public async Task<IReadOnlyList<TransferTargetDto>> ListTransferTargetsAsync(CancellationToken ct)
    {
        var techs = await users.ListByRoleAsync(UserRole.Technician, ct);
        return techs.Select(t => new TransferTargetDto(t.Id, t.DisplayName, presence.IsOnline(t.Id)))
            .OrderByDescending(t => t.IsOnline).ThenBy(t => t.DisplayName).ToList();
    }
}
