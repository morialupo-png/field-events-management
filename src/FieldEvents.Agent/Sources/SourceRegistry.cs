using FieldEvents.Agent.Configuration;
using FieldEvents.Agent.Intake;
using Microsoft.Extensions.Options;

namespace FieldEvents.Agent.Sources;

/// <summary>
/// Starts one isolated loop per enabled pull-based source. A failing source is restarted with a
/// delay and never affects the other sources or the forwarder.
/// </summary>
public sealed class SourceRegistry(
    IEnumerable<IEventSource> sourceTypes,
    IOptions<AgentOptions> options,
    IServiceScopeFactory scopes,
    ILogger<SourceRegistry> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var byType = sourceTypes.ToDictionary(s => s.Type, StringComparer.OrdinalIgnoreCase);
        var loops = new List<Task>();

        foreach (var cfg in options.Value.Sources.Where(s => s.Enabled))
        {
            if (cfg.Type.Equals("Webhook", StringComparison.OrdinalIgnoreCase)) continue; // push-based, served by Kestrel
            if (!byType.TryGetValue(cfg.Type, out var impl))
            {
                logger.LogError("Source {SourceId}: unknown type {Type} - skipped", cfg.Id, cfg.Type);
                continue;
            }
            loops.Add(RunIsolatedAsync(impl, cfg, stoppingToken));
        }
        return Task.WhenAll(loops);
    }

    private async Task RunIsolatedAsync(IEventSource source, SourceOptions cfg, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                logger.LogInformation("Starting source {SourceId} ({Type})", cfg.Id, cfg.Type);
                await using var scope = scopes.CreateAsyncScope();
                await source.RunAsync(cfg, scope.ServiceProvider.GetRequiredService<EventIntake>(), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                logger.LogError(ex, "Source {SourceId} crashed - restarting in 10s", cfg.Id);
                await Task.Delay(TimeSpan.FromSeconds(10), ct);
            }
        }
    }
}
