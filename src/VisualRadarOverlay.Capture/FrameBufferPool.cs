using System.Threading;

namespace VisualRadarOverlay.Capture;

public sealed class FrameBufferPool
{
    private readonly byte[][] _buffers;
    private int _nextIndex = -1;
    private long _nextVersion;

    public FrameBufferPool(
        int width,
        int height,
        CapturePixelFormat pixelFormat = CapturePixelFormat.Bgra32,
        int bufferCount = 3)
    {
        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height));
        }

        if (bufferCount < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(bufferCount), "At least two buffers are required.");
        }

        Width = width;
        Height = height;
        PixelFormat = pixelFormat;
        Stride = width * 4;
        _buffers = Enumerable.Range(0, bufferCount)
            .Select(_ => new byte[Stride * height])
            .ToArray();
    }

    public int Width { get; }

    public int Height { get; }

    public int Stride { get; }

    public CapturePixelFormat PixelFormat { get; }

    public int BufferCount => _buffers.Length;

    public CaptureFrame RentNext(DateTimeOffset capturedAt)
    {
        var index = Interlocked.Increment(ref _nextIndex) % _buffers.Length;
        var version = Interlocked.Increment(ref _nextVersion);
        return new CaptureFrame(_buffers[index], Width, Height, Stride, PixelFormat, version, capturedAt);
    }
}
