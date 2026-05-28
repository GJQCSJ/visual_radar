using System.Collections.Concurrent;

namespace VisualRadarOverlay.Diagnostics;

public sealed class PerfCounters
{
    private readonly ConcurrentDictionary<string, double> _lastDurationsMilliseconds = new(StringComparer.OrdinalIgnoreCase);

    public void Set(string name, double elapsedMilliseconds)
    {
        _lastDurationsMilliseconds[name] = elapsedMilliseconds;
    }

    public double Get(string name, double fallback = 0d)
    {
        return _lastDurationsMilliseconds.TryGetValue(name, out var value) ? value : fallback;
    }

    public IReadOnlyDictionary<string, double> Snapshot()
    {
        return new Dictionary<string, double>(_lastDurationsMilliseconds);
    }
}
