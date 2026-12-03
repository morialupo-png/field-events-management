using FieldEvents.Api.Auth;
using FieldEvents.Application.Abstractions;
using FieldEvents.Domain.Users;
using FieldEvents.Infrastructure.Notifications;
using Microsoft.Extensions.Options;

namespace FieldEvents.Api.Endpoints;

public static class PushEndpoints
{
    public sealed record SubscriptionKeys(string P256dh, string Auth);
    public sealed record SubscribeRequest(string Endpoint, SubscriptionKeys Keys);

    /// <summary>
    /// Stores the browser's PushSubscription per user/device. Called by the Angular app after the
    /// user grants notification permission (and again on every login, which re-binds the device
    /// to the logged-in user and refreshes rotated keys).
    /// </summary>
    public static IEndpointRouteBuilder MapPushEndpoints(this IEndpointRouteBuilder app)
    {
        var push = app.MapGroup("/api/push").WithTags("Push").RequireAuthorization(Policies.AnyUser);

        push.MapGet("/vapid-public-key", (IOptions<VapidOptions> o) =>
            Results.Ok(new { publicKey = o.Value.PublicKey, enabled = o.Value.IsConfigured }));

        push.MapPost("/subscriptions", async (SubscribeRequest r, ICurrentUser user, IPushSubscriptionRepository repo,
            IUnitOfWork uow, TimeProvider clock, IOptions<VapidOptions> vapid, CancellationToken ct) =>
        {
            // The server later POSTs to this URL, so only known push services are accepted (SSRF).
            if (!vapid.Value.IsAllowedEndpoint(r.Endpoint))
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["endpoint"] = ["Must be an https URL of a known push service."] });

            var existing = await repo.FindByEndpointAsync(r.Endpoint, ct);
            if (existing is null) repo.Add(new PushSubscription(user.UserId, r.Endpoint, r.Keys.P256dh, r.Keys.Auth, clock.GetUtcNow()));
            else existing.Refresh(user.UserId, r.Keys.P256dh, r.Keys.Auth);
            await uow.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        push.MapDelete("/subscriptions", async (string endpoint, ICurrentUser user, IPushSubscriptionRepository repo, IUnitOfWork uow, CancellationToken ct) =>
        {
            var s = await repo.FindByEndpointAsync(endpoint, ct);
            if (s is not null && s.UserId == user.UserId) { repo.Remove(s); await uow.SaveChangesAsync(ct); }
            return Results.NoContent();
        });

        return app;
    }
}
