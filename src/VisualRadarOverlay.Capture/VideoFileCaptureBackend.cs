using OpenCvSharp;

namespace VisualRadarOverlay.Capture;

internal sealed class VideoFileCaptureBackend : IFrameCaptureBackend
{
    private readonly VideoCapture _capture;
    private readonly bool _loopPlayback;
    private readonly object _sync = new();
    private readonly string _sourcePath;
    private readonly Mat _decodedFrame = new();

    private VideoFileCaptureBackend(
        VideoCapture capture,
        string sourcePath,
        bool loopPlayback,
        int width,
        int height,
        double framesPerSecond)
    {
        _capture = capture;
        _sourcePath = sourcePath;
        _loopPlayback = loopPlayback;
        Width = width;
        Height = height;
        FramesPerSecond = framesPerSecond;
        Description = $"{Path.GetFileName(sourcePath)} {width}x{height} fps={framesPerSecond:F1}";
    }

    public string BackendName => "video-file";

    public string Description { get; }

    public bool IsFallback => false;

    public int Width { get; }

    public int Height { get; }

    public double FramesPerSecond { get; }

    public static VideoFileCaptureBackend Create(string path, bool loopPlayback)
    {
        var sourcePath = Path.GetFullPath(path);
        if (!File.Exists(sourcePath))
        {
            throw new CaptureBackendException($"Video file was not found: {sourcePath}");
        }

        var capture = new VideoCapture(sourcePath);
        if (!capture.IsOpened())
        {
            capture.Dispose();
            throw new CaptureBackendException($"Failed to open video file: {sourcePath}");
        }

        try
        {
            var width = (int)Math.Round(capture.Get(VideoCaptureProperties.FrameWidth));
            var height = (int)Math.Round(capture.Get(VideoCaptureProperties.FrameHeight));
            var framesPerSecond = capture.Get(VideoCaptureProperties.Fps);

            if (width <= 0 || height <= 0)
            {
                using var probeFrame = new Mat();
                if (!capture.Read(probeFrame) || probeFrame.Empty())
                {
                    throw new CaptureBackendException($"Video file does not contain decodable frames: {sourcePath}");
                }

                width = probeFrame.Cols;
                height = probeFrame.Rows;
                capture.Set(VideoCaptureProperties.PosFrames, 0);
            }

            if (framesPerSecond <= 0)
            {
                framesPerSecond = 30d;
            }

            return new VideoFileCaptureBackend(capture, sourcePath, loopPlayback, width, height, framesPerSecond);
        }
        catch
        {
            capture.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        _decodedFrame.Dispose();
        _capture.Dispose();
    }

    public bool TryCapture(CaptureFrame frame, int timeoutMilliseconds)
    {
        lock (_sync)
        {
            ValidateFrame(frame);

            if (!ReadNextFrame(_decodedFrame))
            {
                return false;
            }

            using var target = Mat.FromPixelData(frame.Height, frame.Width, MatType.CV_8UC4, frame.Buffer, frame.Stride);
            switch (_decodedFrame.Channels())
            {
                case 4:
                    _decodedFrame.CopyTo(target);
                    break;
                case 3:
                    Cv2.CvtColor(_decodedFrame, target, ColorConversionCodes.BGR2BGRA);
                    break;
                case 1:
                    Cv2.CvtColor(_decodedFrame, target, ColorConversionCodes.GRAY2BGRA);
                    break;
                default:
                    throw new CaptureBackendException($"Unsupported video pixel format with {_decodedFrame.Channels()} channels from {_sourcePath}.");
            }

            return true;
        }
    }

    private bool ReadNextFrame(Mat destination)
    {
        if (_capture.Read(destination) && !destination.Empty())
        {
            return true;
        }

        if (!_loopPlayback)
        {
            return false;
        }

        _capture.Set(VideoCaptureProperties.PosFrames, 0);
        return _capture.Read(destination) && !destination.Empty();
    }

    private void ValidateFrame(CaptureFrame frame)
    {
        if (frame.Width != Width || frame.Height != Height)
        {
            throw new CaptureBackendException(
                $"Capture frame shape mismatch. Backend={Width}x{Height}, frame={frame.Width}x{frame.Height}.");
        }
    }
}
