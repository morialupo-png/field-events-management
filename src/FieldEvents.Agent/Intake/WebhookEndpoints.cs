namespace FieldEvents.Agent.Intake;

/// <summary>
/// How the Agent is exposed to the outside world: an HTTPS endpoint per source.
/// POST /sources/{sourceId}/events  (header X-Source-Key)
/// 202 = durably accepted (will be delivered), 200 = duplicate, 400 = invalid, 401 = unknown source/key.
/// </summary>
public static class WebhookEndpoints
{
    public static IEndpointRouteBuilder MapWebhookEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/sources/{sourceId}/events", async (string sourceId, SourceEventPayload payload, HttpRequest http,
            ISourceAuthenticator auth, EventIntake intake, CancellationToken ct) =>
        {
            var source = auth.Authenticate(sourceId, http.Headers[ApiKeySourceAuthenticator.HeaderName]);
            if (source is null) return Results.Unauthorized();

            var result = await intake.AcceptAsync(source.Id, payload, ct);
            return result.Status switch
            {
                IntakeStatus.Accepted => Results.Accepted(value: new { ingestionId = result.IngestionId }),
                IntakeStatus.Duplicate => Results.Ok(new { ingestionId = result.IngestionId, duplicate = true }),
                _ => Results.ValidationProblem(result.Errors!)
            };
        })
        .RequireRateLimiting("sources");
        return app;
    }
}
