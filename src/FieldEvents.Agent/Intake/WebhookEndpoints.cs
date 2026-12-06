using FieldEvents.Agent.Configuration;
using Microsoft.Extensions.Options;

namespace FieldEvents.Agent.Intake;

/// <summary>
/// How the Agent is exposed to the outside world: an HTTPS endpoint per source.
/// POST /sources/{sourceId}/events  (header X-Source-Key)
/// 202 = durably accepted (will be delivered), 200 = duplicate, 400 = invalid or not HTTPS, 401 = unknown source/key.
/// </summary>
public static class WebhookEndpoints
{
    public static IEndpointRouteBuilder MapWebhookEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/sources/{sourceId}/events", async (string sourceId, SourceEventPayload payload, HttpRequest http,
            ISourceAuthenticator auth, EventIntake intake, IOptions<AgentOptions> options, CancellationToken ct) =>
        {
            // Checked before the key is even looked at: a key sent over plain HTTP is already exposed,
            // and the source must be fixed to use HTTPS.
            if (options.Value.RequireHttpsIntake && !http.IsHttps)
                return Results.Problem(title: "HTTPS is required", detail: "Send events to the Agent over HTTPS.",
                    statusCode: StatusCodes.Status400BadRequest);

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
