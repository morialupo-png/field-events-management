using FieldEvents.Agent.Configuration;
using FieldEvents.Agent.Intake;

namespace FieldEvents.Agent.Sources;

/// <summary>
/// Extension point for PULL-based sources (poll an external system, read a serial/MQTT feed...).
/// PUSH-based sources need no code at all - just a "Webhook" entry in configuration.
/// <para>Adding a new source type = implement this interface + register it in <see cref="SourceRegistry"/>.
/// The intake, outbox, retry and security pipeline are reused as-is.</para>
/// </summary>
public interface IEventSource
{
    /// <summary>Matches <see cref="SourceOptions.Type"/>.</summary>
    string Type { get; }

    /// <summary>Runs until cancelled; reports each event through <paramref name="intake"/>.</summary>
    Task RunAsync(SourceOptions options, EventIntake intake, CancellationToken ct);
}
