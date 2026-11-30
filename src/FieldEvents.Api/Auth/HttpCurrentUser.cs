using FieldEvents.Application.Abstractions;
using FieldEvents.Domain.Users;

namespace FieldEvents.Api.Auth;

/// <summary>Adapts the authenticated HttpContext principal to the application's ICurrentUser port.</summary>
public sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private System.Security.Claims.ClaimsPrincipal Principal =>
        accessor.HttpContext?.User ?? throw new InvalidOperationException("No HTTP context.");

    public Guid UserId => Guid.Parse(Principal.FindFirst("sub")?.Value ?? throw new UnauthorizedAccessException());

    public UserRole Role => Enum.Parse<UserRole>(Principal.FindFirst("role")?.Value ?? throw new UnauthorizedAccessException());
}
