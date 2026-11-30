using FieldEvents.Api.Auth;
using FieldEvents.Application.Abstractions;
using FieldEvents.Domain.Users;
using Microsoft.AspNetCore.Identity;

namespace FieldEvents.Api.Endpoints;

public static class AuthEndpoints
{
    public sealed record LoginRequest(string UserName, string Password);
    public sealed record LoginResponse(string AccessToken, DateTimeOffset ExpiresAt, Guid UserId, string DisplayName, string Role);

    /// <summary>DEMO login (local users). Production: OIDC Authorization Code + PKCE against the org IdP.</summary>
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/auth/login", async (LoginRequest req, IUserRepository users, TokenService tokens, CancellationToken ct) =>
        {
            var user = await users.FindByUserNameAsync(req.UserName, ct);
            if (user is not { IsActive: true, PasswordHash: not null }) return Results.Unauthorized();

            var result = new PasswordHasher<AppUser>().VerifyHashedPassword(user, user.PasswordHash, req.Password);
            if (result == PasswordVerificationResult.Failed) return Results.Unauthorized();

            var (token, expires) = tokens.Issue(user);
            return Results.Ok(new LoginResponse(token, expires, user.Id, user.DisplayName, user.Role.ToString()));
        })
        .AllowAnonymous()
        .RequireRateLimiting("login")
        .WithTags("Auth");
        return app;
    }
}
