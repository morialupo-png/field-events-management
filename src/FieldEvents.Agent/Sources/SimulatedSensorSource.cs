using FieldEvents.Agent.Configuration;
using FieldEvents.Agent.Intake;

namespace FieldEvents.Agent.Sources;

/// <summary>Demo pull-source: emits a random sensor alarm every N seconds (disabled by default).</summary>
public sealed class SimulatedSensorSource(TimeProvider clock, ILogger<SimulatedSensorSource> logger) : IEventSource
{
    private static readonly string[] Alarms = ["חיישן לחץ מים חריג", "תקלת מתח בארון חשמל", "חיישן עשן הופעל", "רמזור מושבת"];

    public string Type => "Simulated";

    public async Task RunAsync(SourceOptions options, EventIntake intake, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(1, options.IntervalSeconds)), clock);
        var n = 0;
        while (await timer.WaitForNextTickAsync(ct))
        {
            n++;
            var payload = new SourceEventPayload(
                ExternalId: $"sim-{clock.GetUtcNow():yyyyMMddHHmmss}-{n}",
                Title: Alarms[Random.Shared.Next(Alarms.Length)],
                Description: $"התראה מדומה #{n}",
                Latitude: 31.7683 + Random.Shared.NextDouble() / 50,
                Longitude: 35.2137 + Random.Shared.NextDouble() / 50,
                Priority: n % 5 == 0 ? "Critical" : "Normal",
                OccurredAt: clock.GetUtcNow());
            var r = await intake.AcceptAsync(options.Id, payload, ct);
            logger.LogDebug("Simulated event {N}: {Status}", n, r.Status);
        }
    }
}
