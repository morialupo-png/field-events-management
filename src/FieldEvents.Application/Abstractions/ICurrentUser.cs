using FieldEvents.Domain.Events;
using FieldEvents.Domain.Users;

namespace FieldEvents.Application.Abstractions;

/// <summary>The authenticated caller, resolved from the JWT by the API layer.</summary>
public interface ICurrentUser
{
    Guid UserId { get; }
    UserRole Role { get; }
    Actor AsActor() => new(UserId, Role);
}
