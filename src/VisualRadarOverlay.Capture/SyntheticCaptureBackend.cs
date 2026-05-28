namespace VisualRadarOverlay.Capture;

internal sealed class SyntheticCaptureBackend : IFrameCaptureBackend
{
    private readonly DateTimeOffset _startedAt = DateTimeOffset.UtcNow;

    public SyntheticCaptureBackend(int width, int height)
    {
        Width = width;
        Height = height;
    }

    public string BackendName => "synthetic";

    public string Description => "synthetic fallback scene";

    public bool IsFallback => true;

    public int Width { get; }

    public int Height { get; }

    public void Dispose()
    {
    }

    public bool TryCapture(CaptureFrame frame, int timeoutMilliseconds)
    {
        _ = timeoutMilliseconds;
        FillSyntheticFrame(frame);
        return true;
    }

    private void FillSyntheticFrame(CaptureFrame frame)
    {
        var elapsedSeconds = (frame.CapturedAt - _startedAt).TotalSeconds;
        var buffer = frame.Buffer.AsSpan();

        for (var y = 0; y < frame.Height; y++)
        {
            var skyBlend = Math.Clamp(y / (float)frame.Height, 0f, 1f);
            var baseBlue = (byte)(120 - (skyBlend * 35));
            var baseGreen = (byte)(80 - (skyBlend * 25));
            var baseRed = (byte)(35 + (skyBlend * 20));
            var rowStart = y * frame.Stride;

            for (var x = 0; x < frame.Width; x++)
            {
                var offset = rowStart + (x * 4);
                buffer[offset] = baseBlue;
                buffer[offset + 1] = baseGreen;
                buffer[offset + 2] = baseRed;
                buffer[offset + 3] = 255;
            }
        }

        DrawHorizon(frame, frame.Height / 2);

        var targetA = (
            X: (int)(frame.Width * (0.15 + (0.55 * ((Math.Sin(elapsedSeconds * 0.55) + 1d) * 0.5)))),
            Y: (int)(frame.Height * (0.18 + (0.22 * ((Math.Cos(elapsedSeconds * 0.8) + 1d) * 0.5)))));

        var targetB = (
            X: (int)(frame.Width * (0.70 + (0.12 * Math.Sin(elapsedSeconds * 0.9)))),
            Y: (int)(frame.Height * (0.30 + (0.18 * Math.Sin(elapsedSeconds * 0.35 + 0.8)))));

        DrawSquare(frame, targetA.X, targetA.Y, 5, 245, 245, 245);
        DrawSquare(frame, targetB.X, targetB.Y, 4, 245, 245, 90);
    }

    private static void DrawHorizon(CaptureFrame frame, int y)
    {
        var buffer = frame.Buffer.AsSpan();
        for (var x = 0; x < frame.Width; x++)
        {
            var offset = (y * frame.Stride) + (x * 4);
            buffer[offset] = 160;
            buffer[offset + 1] = 155;
            buffer[offset + 2] = 140;
            buffer[offset + 3] = 255;
        }
    }

    private static void DrawSquare(CaptureFrame frame, int centerX, int centerY, int radius, byte red, byte green, byte blue)
    {
        var buffer = frame.Buffer.AsSpan();
        var left = Math.Max(0, centerX - radius);
        var right = Math.Min(frame.Width - 1, centerX + radius);
        var top = Math.Max(0, centerY - radius);
        var bottom = Math.Min(frame.Height - 1, centerY + radius);

        for (var y = top; y <= bottom; y++)
        {
            var rowStart = y * frame.Stride;
            for (var x = left; x <= right; x++)
            {
                var offset = rowStart + (x * 4);
                buffer[offset] = blue;
                buffer[offset + 1] = green;
                buffer[offset + 2] = red;
                buffer[offset + 3] = 255;
            }
        }
    }
}
