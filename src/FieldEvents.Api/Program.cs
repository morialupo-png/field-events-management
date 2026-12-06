using System.Text;
using Microsoft.AspNetCore.RateLimiting;
using FieldEvents.Api.Auth;
using FieldEvents.Api.Endpoints;
using FieldEvents.Api.Errors;
using FieldEvents.Api.Realtime;
using FieldEvents.Application;
using FieldEvents.Application.Abstractions;
using FieldEvents.Application.Notifications;
using FieldEvents.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.SignalR;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// ---- Layers --------------------------------------------------------------------------------
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddSingleton<TokenService>();

// ---- Real-time -----------------------------------------------------------------------------
builder.Services.AddSignalR();
builder.Services.AddSingleton<IUserIdProvider, SubClaimUserIdProvider>();
builder.Services.AddScoped<IRealtimeNotifier, SignalRRealtimeNotifier>();

// ---- Authentication: two separate schemes (users vs. machines) --------------------------------
builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.Section));
builder.Services.Configure<AgentClientOptions>(builder.Configuration.GetSection(AgentClientOptions.Section));
var jwt = builder.Configuration.GetSection(JwtOptions.Section).Get<JwtOptions>() ?? new JwtOptions();
if (Encoding.UTF8.GetByteCount(jwt.SigningKey) < 32)
    throw new InvalidOperationException("Jwt:SigningKey must be at least 32 bytes (use user-secrets / env vars, never commit it).");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false; // keep "sub"/"role" as-is
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
            NameClaimType = "name",
            RoleClaimType = "role",
            ClockSkew = TimeSpan.FromSeconds(30)
        };
        // Browsers cannot set headers on WebSockets - SignalR sends the token in the query string
        // (only accepted for the hub path; TLS protects it in transit).
        o.Events = new JwtBearerEvents
        {
            OnMessageReceived = ctx =>
            {
                var token = ctx.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(token) && ctx.HttpContext.Request.Path.StartsWithSegments(NotificationsHub.Path))
                    ctx.Token = token;
                return Task.CompletedTask;
            }
        };
    })
    .AddScheme<AuthenticationSchemeOptions, AgentApiKeyHandler>(AgentApiKeyHandler.SchemeName, null);

builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Policies.AnyUser, p => p.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme).RequireRole(Roles.Dispatcher, Roles.Technician))
    .AddPolicy(Policies.Dispatcher, p => p.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme).RequireRole(Roles.Dispatcher))
    .AddPolicy(Policies.Technician, p => p.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme).RequireRole(Roles.Technician))
    .AddPolicy(Policies.Agent, p => p.AddAuthenticationSchemes(AgentApiKeyHandler.SchemeName).RequireRole("Agent"));

// ---- Cross-cutting -------------------------------------------------------------------------
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddHealthChecks();
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddFixedWindowLimiter("login", l => { l.PermitLimit = 10; l.Window = TimeSpan.FromMinutes(1); });
});
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));

var app = builder.Build();

app.UseExceptionHandler();
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.UseHttpsRedirection();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapAuthEndpoints();
app.MapIngestEndpoints();
app.MapEventEndpoints();
app.MapPushEndpoints();
// Close an open hub connection when its token expires: otherwise a connection opened with a
// valid token would keep receiving events after the token is no longer valid.
app.MapHub<NotificationsHub>(NotificationsHub.Path, o => o.CloseOnAuthenticationExpiration = true);
app.MapHealthChecks("/health");

// Demo users (known password) only outside Production.
var seedDemoUsers = app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Testing");
await app.Services.InitializeDatabaseAsync(seedDemoUsers);
app.Run();

public partial class Program; // for WebApplicationFactory in integration tests
