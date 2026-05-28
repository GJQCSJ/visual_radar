namespace VisualRadarOverlay.Capture;

public sealed class CaptureFrame
{
    public CaptureFrame(
        byte[] buffer,
        int width,
        int height,
        int stride,
        CapturePixelFormat pixelFormat,
        long version,
        DateTimeOffset capturedAt)
    {
        Buffer = buffer;
        Width = width;
        Height = height;
        Stride = stride;
        PixelFormat = pixelFormat;
        Version = version;
        CapturedAt = capturedAt;
    }

    public byte[] Buffer { get; }

    public int Width { get; }

    public int Height { get; }

    public int Stride { get; }

    public CapturePixelFormat PixelFormat { get; }

    public long Version { get; }

    public DateTimeOffset CapturedAt { get; }
}
