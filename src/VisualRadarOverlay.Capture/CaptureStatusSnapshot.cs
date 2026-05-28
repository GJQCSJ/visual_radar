namespace VisualRadarOverlay.Capture;

public sealed record CaptureStatusSnapshot(
    string BackendName,
    bool IsFallback,
    bool IsHealthy,
    int Width,
    int Height,
    string Message)
{
    public static CaptureStatusSnapshot Uninitialized { get; } =
        new("uninitialized", true, false, 0, 0, "capture service not started");
}
