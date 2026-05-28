using System.Text;

namespace VisualRadarOverlay.Diagnostics;

public sealed class RuntimeTelemetryWriter
{
    private readonly DebugFrameDumper _debugFrameDumper;
    private readonly PerfCounters _perfCounters;
    private readonly Func<string> _summaryProvider;

    public RuntimeTelemetryWriter(
        DebugFrameDumper debugFrameDumper,
        PerfCounters perfCounters,
        Func<string> summaryProvider)
    {
        _debugFrameDumper = debugFrameDumper;
        _perfCounters = perfCounters;
        _summaryProvider = summaryProvider;
    }

    public async Task RunAsync(TimeSpan interval, CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(interval);
        while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
        {
            var snapshot = _perfCounters.Snapshot();
            var builder = new StringBuilder();
            builder.AppendLine($"utc={DateTimeOffset.UtcNow:O}");

            foreach (var entry in snapshot.OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase))
            {
                builder.AppendLine($"{entry.Key}={entry.Value:F3}");
            }

            builder.AppendLine(_summaryProvider());

            await _debugFrameDumper
                .DumpTextAsync("telemetry", "runtime_status", builder.ToString(), cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
