namespace VisualRadarOverlay.Capture;

internal interface IFrameCaptureBackend : IDisposable
{
    string BackendName { get; }

    string Description { get; }

    bool IsFallback { get; }

    int Width { get; }

    int Height { get; }

    bool TryCapture(CaptureFrame frame, int timeoutMilliseconds);
}
