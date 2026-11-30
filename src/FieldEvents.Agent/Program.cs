using System.Threading.RateLimiting;
using FieldEvents.Agent.Configuration;
using FieldEvents.Agent.Forwarding;
using FieldEvents.Agent.Intake;
using FieldEvents.Agent.Outbox;
using FieldEvents.Agent.Sources;
using FieldEvents.Contracts;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

// The Agent is a .NET Worker Service with an embedded Kestrel listener:
//  * Kestrel  - push-based sources (webhooks) reach the agent over HTTPS
//  * Workers  - pull-based sources + the outbox forwarder
// It runs as a Windows Service, systemd unit or container (same binary).
var builder = WebApplication.CreateBuilder(args);
builder.Host.UseWindowsService().UseSystemd();

builder.Services.AddOptions<AgentOptions>().Bind(builder.Configuration.GetSection(AgentOptions.Section))
    .Validate(o => !string.IsNullOrWhiteSpace(o.AgentKey), "Agent:AgentKey is required (set via env var Agent__AgentKey).")
    .Validate(o => o.ServerBaseUrl.Scheme == Uri.UriSchemeHttps || o.ServerBaseUrl.IsLoopback, "ServerBaseUrl must use HTTPS.")
    .ValidateOnStart();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IOutbox, SqliteOutbox>();
builder.Services.AddSingleton<ForwardSignal>();
builder.Services.AddSingleton<ISourceAuthenticator, ApiKeySourceAuthenticator>();
builder.Services.AddScoped<EventIntake>();

// Pull-based source types (extension point)
builder.Services.AddSingleton<IEventSource, SimulatedSensorSource>();
builder.Services.AddHostedService<SourceRegistry>();

// Agent -> Server: typed HttpClient with auth headers + standard resilience (timeouts, short retries,
// circuit breaker). Long outages are handled by the outbox, not by holding the request open.
builder.Services.AddHttpClient<CentralServerClient>((sp, http) =>
    {
        var o = sp.GetRequiredService<IOptions<AgentOptions>>().Value;
        http.BaseAddress = o.ServerBaseUrl;
        http.DefaultRequestHeaders.Add(AgentHeaders.AgentId, o.AgentId);
        http.DefaultRequestHeaders.Add(AgentHeaders.AgentKey, o.AgentKey);
    })
    .AddStandardResilienceHandler();
builder.Services.AddSingleton<OutboxForwarder>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<OutboxForwarder>());

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // Per-source limit: a misbehaving source cannot flood the agent.
    o.AddPolicy("sources", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Request.RouteValues["sourceId"]?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) }));
});
builder.Services.AddProblemDetails();

var app = builder.Build();
app.UseExceptionHandler();
app.UseRateLimiter();
app.MapWebhookEndpoints();

// Operational visibility: queue depth = how far behind the server we are.
app.MapGet("/health", async (IOutbox outbox, CancellationToken ct) =>
{
    var s = await outbox.GetStatsAsync(ct);
    return Results.Ok(new { status = "Healthy", outbox = s });
});

app.Run();

public partial class Program;
