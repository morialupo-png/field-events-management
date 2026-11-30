using System.ComponentModel.DataAnnotations;
using FieldEvents.Api.Auth;
using FieldEvents.Application.Ingestion;
using FieldEvents.Contracts;

namespace FieldEvents.Api.Endpoints;

public static class IngestEndpoints
{
    /// <summary>
    /// Agent -> Server. Returns 201 for a new event and 200 for a duplicate (same IngestionId),
    /// so the Agent can safely retry. 4xx = permanent failure (do not retry), 5xx = transient.
    /// </summary>
    public static IEndpointRouteBuilder MapIngestEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/ingest/events", async (IngestEventRequest req, HttpContext http, IngestEventHandler handler, CancellationToken ct) =>
        {
            var errors = Validate(req);
            if (errors.Count > 0) return Results.ValidationProblem(errors);

            var agentId = http.User.FindFirst("sub")!.Value;
            var result = await handler.HandleAsync(req, agentId, ct);
            return result.Duplicate ? Results.Ok(result) : Results.Created($"/api/events/{result.EventId}", result);
        })
        .RequireAuthorization(Policies.Agent)
        .WithTags("Ingestion");
        return app;
    }

    private static Dictionary<string, string[]> Validate(IngestEventRequest r)
    {
        var e = new Dictionary<string, string[]>();
        if (r.IngestionId == Guid.Empty) e["ingestionId"] = ["Required."];
        if (string.IsNullOrWhiteSpace(r.SourceId) || r.SourceId.Length > 100) e["sourceId"] = ["Required, max 100 chars."];
        if (string.IsNullOrWhiteSpace(r.Title) || r.Title.Length > 200) e["title"] = ["Required, max 200 chars."];
        if (r.Description?.Length > 2000) e["description"] = ["Max 2000 chars."];
        if (r.Latitude is < -90 or > 90) e["latitude"] = ["Out of range."];
        if (r.Longitude is < -180 or > 180) e["longitude"] = ["Out of range."];
        if ((r.Latitude is null) != (r.Longitude is null)) e["location"] = ["Latitude and longitude must be provided together."];
        return e;
    }
}
