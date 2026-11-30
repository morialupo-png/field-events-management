using FieldEvents.Domain.Users;

namespace FieldEvents.Domain.Events;

/// <summary>Who performs an action - captured in history for auditing.</summary>
public sealed record Actor(Guid UserId, UserRole Role);
