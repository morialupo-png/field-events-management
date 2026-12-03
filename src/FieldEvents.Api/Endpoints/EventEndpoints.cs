using FieldEvents.Api.Auth;
using FieldEvents.Application.Events;
using FieldEvents.Application.Technicians;
using FieldEvents.Domain.Common;
using FieldEvents.Domain.Events;

namespace FieldEvents.Api.Endpoints;

public static class EventEndpoints
{
    public sealed record AssignRequest(Guid TechnicianId);
    public sealed record TransferRequest(Guid ToTechnicianId, string? Note);
    public sealed record TransitionRequest(string? Note);
    public sealed record PriorityRequest(EventPriority Priority);
    public sealed record CommentRequest(string Text);

    /// <summary>
    /// Authorization is layered: (1) policy per endpoint (role), (2) data scoping in the query
    /// services, (3) role + ownership rules inside the domain aggregate. The UI only hides buttons.
    /// </summary>
    public static IEndpointRouteBuilder MapEventEndpoints(this IEndpointRouteBuilder app)
    {
        var events = app.MapGroup("/api/events").WithTags("Events").RequireAuthorization(Policies.AnyUser);

        // Dispatcher: all active events. Technician: only own events (scoped on the server).
        events.MapGet("/", (EventQueries q, CancellationToken ct) => q.ListVisibleEventsAsync(ct));
        events.MapGet("/{id:guid}", (Guid id, EventQueries q, CancellationToken ct) => q.GetDetailsAsync(id, ct));

        events.MapPost("/{id:guid}/assign", async (Guid id, AssignRequest r, EventCommands c, CancellationToken ct) =>
        { await c.AssignAsync(id, r.TechnicianId, ct); return Results.NoContent(); })
            .RequireAuthorization(Policies.Dispatcher);

        // Both roles may transfer (technician: only own events - enforced by the domain).
        events.MapPost("/{id:guid}/transfer", async (Guid id, TransferRequest r, EventCommands c, CancellationToken ct) =>
        { await c.TransferAsync(id, r.ToTechnicianId, r.Note, ct); return Results.NoContent(); });

        events.MapPost("/{id:guid}/transitions/{trigger}", async (Guid id, string trigger, TransitionRequest? r, EventCommands c, CancellationToken ct) =>
        {
            if (!Enum.TryParse<EventTrigger>(trigger, true, out var t)) throw new DomainException($"Unknown trigger '{trigger}'.");
            await c.FireAsync(id, t, r?.Note, ct);
            return Results.NoContent();
        });

        events.MapPut("/{id:guid}/priority", async (Guid id, PriorityRequest r, EventCommands c, CancellationToken ct) =>
        { await c.ChangePriorityAsync(id, r.Priority, ct); return Results.NoContent(); });

        events.MapPost("/{id:guid}/comments", async (Guid id, CommentRequest r, EventCommands c, CancellationToken ct) =>
        { await c.AddCommentAsync(id, r.Text, ct); return Results.NoContent(); });

        events.MapPost("/{id:guid}/claim-requests", async (Guid id, EventCommands c, CancellationToken ct) =>
        { await c.RequestClaimAsync(id, ct); return Results.Accepted(); })
            .RequireAuthorization(Policies.Technician);

        // Workload of every technician: dispatcher only.
        app.MapGet("/api/technicians", (TechnicianQueries q, CancellationToken ct) => q.ListAsync(ct))
            .RequireAuthorization(Policies.Dispatcher)
            .WithTags("Technicians");

        // Transfer targets (name + online), without workload: any signed-in user.
        app.MapGet("/api/technicians/transfer-targets", (TechnicianQueries q, CancellationToken ct) => q.ListTransferTargetsAsync(ct))
            .RequireAuthorization(Policies.AnyUser)
            .WithTags("Technicians");

        return app;
    }
}
