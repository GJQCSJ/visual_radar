using System.Threading;

namespace VisualRadarOverlay.Capture;

public sealed class LatestFrameSlot
{
    private CaptureFrame? _latest;
    private long _version;

    public long LatestVersion => Volatile.Read(ref _version);

    public void Publish(CaptureFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        Volatile.Write(ref _latest, frame);
        Interlocked.Exchange(ref _version, frame.Version);
    }

    public bool TryGetLatest(out CaptureFrame frame)
    {
        var latest = Volatile.Read(ref _latest);
        if (latest is null)
        {
            frame = null!;
            return false;
        }

        frame = latest;
        return true;
    }

    public bool TryGetIfNewer(long lastSeenVersion, out CaptureFrame frame)
    {
        if (!TryGetLatest(out frame))
        {
            return false;
        }

        return frame.Version > lastSeenVersion;
    }
}
