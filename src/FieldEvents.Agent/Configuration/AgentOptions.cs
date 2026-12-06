namespace FieldEvents.Agent.Configuration;

public sealed class AgentOptions
{
    public const string Section = "Agent";

    public string AgentId { get; set; } = "agent-01";
    /// <summary>Supplied via environment variable / secret store - never committed.</summary>
    public string AgentKey { get; set; } = "";
    public Uri ServerBaseUrl { get; set; } = new("https://localhost:7100");
    public string OutboxPath { get; set; } = "data/agent-outbox.db";
    public int ForwardBatchSize { get; set; } = 50;
    /// <summary>Upper bound of the exponential back-off between delivery attempts.</summary>
    public TimeSpan MaxRetryDelay { get; set; } = TimeSpan.FromMinutes(5);
    /// <summary>Delivered rows are kept for troubleshooting, then purged.</summary>
    public TimeSpan DeliveredRetention { get; set; } = TimeSpan.FromDays(3);

    /// <summary>
    /// Reject events that reach the intake endpoint over plain HTTP (source keys and event data
    /// travel in that request). On by default; turned off only in appsettings.Development.json
    /// so the local demo can run over http://localhost.
    /// </summary>
    public bool RequireHttpsIntake { get; set; } = true;

    public List<SourceOptions> Sources { get; set; } = [];
}

public sealed class SourceOptions
{
    /// <summary>Logical id, e.g. "sensor-gateway", "municipal-crm". Appears on every event.</summary>
    public string Id { get; set; } = "";
    /// <summary>Webhook (push, HTTP) | Simulated (pull, demo). New types = new IEventSource class.</summary>
    public string Type { get; set; } = "Webhook";
    public bool Enabled { get; set; } = true;
    /// <summary>SHA-256 (hex) of the source's API key - for Webhook sources.</summary>
    public string? ApiKeyHash { get; set; }
    /// <summary>Polling interval for pull-based sources.</summary>
    public int IntervalSeconds { get; set; } = 30;
}
