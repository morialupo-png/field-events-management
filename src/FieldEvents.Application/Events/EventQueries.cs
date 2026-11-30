using FieldEvents.Application.Abstractions;
using FieldEvents.Application.Common;
using FieldEvents.Domain.Events;
using FieldEvents.Domain.Users;

namespace FieldEvents.Application.Events;

/// <summary>
/// Read side. Data scoping is enforced here on the server: a technician only ever receives
/// events assigned to him/her, regardless of what the client asks for.
/// </summary>
public sealed class EventQueries(IFieldEventRepository events, IUserRepository users, ICurrentUser currentUser)
{
    public async Task<IReadOnlyList<EventSummaryDto>> ListVisibleEventsAsync(CancellationToken ct)
    {
        var list = currentUser.Role == UserRole.Dispatcher
            ? await events.ListActiveAsync(ct)
            : await events.ListForTechnicianAsync(currentUser.UserId, ct);

        var names = await users.GetDisplayNamesAsync(list.Where(e => e.AssignedTechnicianId is not null).Select(e => e.AssignedTechnicianId!.Value), ct);
        return list.Select(e => e.ToSummary(names)).ToList();
    }

    public async Task<EventDetailsDto> GetDetailsAsync(Guid id, CancellationToken ct)
    {
        var e = await events.GetWithDetailsAsync(id, ct) ?? throw new NotFoundException("Event", id);

        if (currentUser.Role == UserRole.Technician && e.AssignedTechnicianId != currentUser.UserId)
            throw new NotFoundException("Event", id); // don't reveal existence of other technicians' events

        var userIds = e.History.Select(h => h.ChangedByUserId).OfType<Guid>()
            .Concat(e.Comments.Select(c => c.AuthorUserId))
            .Concat(e.AssignedTechnicianId is { } t ? [t] : []);
        var names = await users.GetDisplayNamesAsync(userIds.Distinct(), ct);

        string Name(Guid? id) => id is null ? "מערכת" : names.GetValueOrDefault(id.Value, id.Value.ToString());

        return new EventDetailsDto(
            e.ToSummary(names),
            e.History.OrderBy(h => h.ChangedAt)
                .Select(h => new StatusChangeDto(h.FromStatus?.ToString(), h.ToStatus.ToString(), h.Trigger?.ToString(),
                    h.ChangedByUserId, Name(h.ChangedByUserId), h.ChangedAt, h.Note)).ToList(),
            e.Comments.OrderBy(c => c.CreatedAt)
                .Select(c => new CommentDto(c.Id, c.AuthorUserId, Name(c.AuthorUserId), c.Text, c.CreatedAt)).ToList());
    }
}
