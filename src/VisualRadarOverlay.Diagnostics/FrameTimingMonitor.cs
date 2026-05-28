using System.Diagnostics;

namespace VisualRadarOverlay.Diagnostics;

public sealed class FrameTimingMonitor
{
    private readonly PerfCounters _perfCounters;

    public FrameTimingMonitor(PerfCounters perfCounters)
    {
        _perfCounters = perfCounters;
    }

    public T Measure<T>(string stageName, Func<T> action)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            return action();
        }
        finally
        {
            stopwatch.Stop();
            _perfCounters.Set(stageName, stopwatch.Elapsed.TotalMilliseconds);
        }
    }
}
