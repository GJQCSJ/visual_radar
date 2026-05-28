namespace VisualRadarOverlay.Capture;

public sealed record CaptureServiceOptions(
    double TargetFramesPerSecond,
    int AcquireTimeoutMilliseconds,
    int FallbackWidth,
    int FallbackHeight,
    CaptureInputKind InputKind,
    string? VideoFilePath,
    bool LoopVideoPlayback);
