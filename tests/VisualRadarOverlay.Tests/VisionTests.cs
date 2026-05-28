using System.IO;
using OpenCvSharp;
using VisualRadarOverlay.Capture;
using VisualRadarOverlay.Vision;

namespace VisualRadarOverlay.Tests;

public sealed class VisionTests
{
    [Fact]
    public void SmallTargetDetector_FindsBrightBlob_OnSyntheticFrame()
    {
        const int width = 320;
        const int height = 180;
        var stride = width * 4;
        var firstBuffer = new byte[stride * height];
        var secondBuffer = new byte[stride * height];

        FillBackground(firstBuffer, width, height, stride, 50, 80, 120);
        FillBackground(secondBuffer, width, height, stride, 50, 80, 120);
        DrawSquare(firstBuffer, width, height, stride, 108, 60, 4, 250, 250, 250);
        DrawSquare(secondBuffer, width, height, stride, 140, 82, 4, 250, 250, 250);

        var firstFrame = new CaptureFrame(
            firstBuffer,
            width,
            height,
            stride,
            CapturePixelFormat.Bgra32,
            version: 1,
            capturedAt: DateTimeOffset.UtcNow);

        var secondFrame = new CaptureFrame(
            secondBuffer,
            width,
            height,
            stride,
            CapturePixelFormat.Bgra32,
            version: 2,
            capturedAt: DateTimeOffset.UtcNow.AddMilliseconds(100));

        using var detector = new SmallTargetDetector(
            new GmcEstimator(),
            new MorphologyFusion(),
            new CandidateFilter(),
            new MicroTargetLocalizer(),
            new SuppressionHeatmap(),
            downsampleScale: 1.0f,
            morphologyKernelSize: 7);

        using var firstResult = detector.Scan(firstFrame);
        using var secondResult = detector.Scan(secondFrame);
        var measurements = secondResult.Measurements;

        Assert.Contains(
            measurements,
            measurement => Math.Abs(measurement.X - 140) < 18 && Math.Abs(measurement.Y - 82) < 18);
    }

    [Fact]
    public void SuppressionHeatmap_FollowsUpdatedDynamicMask()
    {
        var suppressionHeatmap = new SuppressionHeatmap();
        using var firstMask = new Mat(new Size(32, 18), MatType.CV_8UC1, Scalar.Black);
        using var secondMask = new Mat(new Size(32, 18), MatType.CV_8UC1, Scalar.Black);

        Cv2.Circle(firstMask, new Point(8, 8), 3, Scalar.White, -1);
        Cv2.Circle(secondMask, new Point(24, 8), 3, Scalar.White, -1);

        suppressionHeatmap.UpdateFromMask(firstMask);
        using var firstHeatmap = suppressionHeatmap.CreateDebugHeatmap();

        suppressionHeatmap.UpdateFromMask(secondMask);
        using var secondHeatmap = suppressionHeatmap.CreateDebugHeatmap();

        Assert.True(firstHeatmap.At<byte>(8, 8) > 0);
        Assert.True(secondHeatmap.At<byte>(8, 24) > secondHeatmap.At<byte>(8, 8));
    }

    [Fact]
    public void CandidateFilter_RejectsStructuredClutterWithoutStaticRegions()
    {
        using var scoreMap = new Mat(new Size(64, 64), MatType.CV_8UC1, Scalar.Black);
        using var grayFrame = new Mat(new Size(64, 64), MatType.CV_8UC1, new Scalar(30));

        Cv2.Rectangle(scoreMap, new Rect(10, 10, 4, 4), Scalar.White, -1);
        Cv2.Rectangle(grayFrame, new Rect(10, 10, 4, 4), new Scalar(220), -1);

        Cv2.Rectangle(scoreMap, new Rect(40, 30, 6, 6), Scalar.White, -1);
        Cv2.Line(grayFrame, new Point(34, 33), new Point(52, 33), new Scalar(255), 1);
        Cv2.Line(grayFrame, new Point(43, 24), new Point(43, 42), new Scalar(255), 1);
        Cv2.Rectangle(grayFrame, new Rect(40, 30, 6, 6), new Scalar(220), -1);

        var filter = new CandidateFilter(maxSurroundingEdgeDensity: 0.14f);
        using var result = filter.Extract(scoreMap, grayFrame, downsampleScale: 1.0f, timestamp: 123);

        Assert.Single(result.Measurements);
        Assert.InRange(result.Measurements[0].X, 9f, 14f);
        Assert.InRange(result.Measurements[0].Y, 9f, 14f);
        Assert.True(result.RejectedByStructure >= 1);
    }

    [Fact]
    public void SmallTargetDetector_FindsTinyDarkDots_OnSingleFrame()
    {
        const int width = 320;
        const int height = 180;
        var stride = width * 4;
        var buffer = new byte[stride * height];

        FillGradientBackground(buffer, width, height, stride);
        DrawSquare(buffer, width, height, stride, 156, 82, 1, 12, 12, 12);
        DrawSquare(buffer, width, height, stride, 214, 116, 1, 16, 16, 16);

        var frame = new CaptureFrame(
            buffer,
            width,
            height,
            stride,
            CapturePixelFormat.Bgra32,
            version: 1,
            capturedAt: DateTimeOffset.UtcNow);

        using var detector = new SmallTargetDetector(
            new GmcEstimator(),
            new MorphologyFusion(),
            new CandidateFilter(),
            new MicroTargetLocalizer(),
            new SuppressionHeatmap());

        using var result = detector.Scan(frame);

        Assert.Contains(result.Measurements, measurement => Math.Abs(measurement.X - 156) <= 8 && Math.Abs(measurement.Y - 82) <= 12);
        Assert.Contains(result.Measurements, measurement => Math.Abs(measurement.X - 214) <= 8 && Math.Abs(measurement.Y - 116) <= 14);
    }

    [Fact]
    public void MicroTargetLocalizer_RetainsIsolatedTarget_WhenDenseClusterWouldOtherwiseConsumeTopK()
    {
        using var grayFrame = CreateGradientGrayFrame(320, 180, 232, 246);

        for (var y = 20; y <= 68; y += 4)
        {
            for (var x = 20; x <= 68; x += 4)
            {
                Cv2.Circle(grayFrame, new Point(x, y), 0, new Scalar(32), -1);
            }
        }

        Cv2.Circle(grayFrame, new Point(250, 104), 0, new Scalar(20), -1);

        var localizer = new MicroTargetLocalizer(
            maxCandidates: 24,
            maxCandidatesPerCell: 3,
            gridCellSizePixels: 80);

        using var extraction = localizer.Extract(grayFrame, timestamp: 123, []);

        Assert.Contains(extraction.Measurements, measurement => Math.Abs(measurement.X - 250) <= 3 && Math.Abs(measurement.Y - 104) <= 3);
    }

    [Fact]
    public void MicroTargetLocalizer_FindsCenterAircraft_OnScreenTestScreenshot()
    {
        var screenshotPath = ResolveRepositoryAssetPath("屏幕测试图.png");
        using var grayFrame = Cv2.ImRead(screenshotPath, ImreadModes.Grayscale);

        Assert.False(grayFrame.Empty());

        var localizer = new MicroTargetLocalizer(
            maxCandidates: 32,
            maxCandidatesPerCell: 4,
            gridCellSizePixels: 160);

        using var extraction = localizer.Extract(grayFrame, timestamp: 123, []);

        Assert.Contains(extraction.Measurements, measurement => Math.Abs(measurement.X - 1244) <= 8 && Math.Abs(measurement.Y - 722) <= 8);
    }

    [Fact]
    public void MicroTargetLocalizer_PrefersMovingTarget_WhenResidualCueIsAvailable()
    {
        using var grayFrame = CreateGradientGrayFrame(320, 180, 232, 246);
        using var motionResidual = new Mat(new Size(320, 180), MatType.CV_8UC1, Scalar.Black);

        for (var y = 24; y <= 72; y += 4)
        {
            for (var x = 20; x <= 68; x += 4)
            {
                Cv2.Circle(grayFrame, new Point(x, y), 0, new Scalar(32), -1);
            }
        }

        var movingTarget = new Point(250, 104);
        Cv2.Circle(grayFrame, movingTarget, 0, new Scalar(18), -1);
        Cv2.Circle(motionResidual, movingTarget, 1, Scalar.White, -1);

        var localizer = new MicroTargetLocalizer(
            maxCandidates: 12,
            maxCandidatesPerCell: 2,
            gridCellSizePixels: 80);

        using var extraction = localizer.Extract(
            grayFrame,
            timestamp: 123,
            existingMeasurements: [],
            motionResidual,
            useMotionCue: true);

        Assert.Contains(extraction.Measurements, measurement => Math.Abs(measurement.X - movingTarget.X) <= 3 && Math.Abs(measurement.Y - movingTarget.Y) <= 3);
    }

    [Fact]
    public void MicroTargetLocalizer_RejectsTexturedClutterWithoutMotionCue()
    {
        using var grayFrame = CreateGradientGrayFrame(320, 180, 232, 246);

        for (var y = 92; y <= 116; y++)
        {
            for (var x = 212; x <= 236; x++)
            {
                var checker = ((x + y) & 1) == 0 ? (byte)160 : (byte)245;
                grayFrame.Set(y, x, checker);
            }
        }

        Cv2.Circle(grayFrame, new Point(224, 104), 0, new Scalar(20), -1);

        var localizer = new MicroTargetLocalizer(maxCandidates: 16);
        using var extraction = localizer.Extract(grayFrame, timestamp: 123, []);

        Assert.DoesNotContain(extraction.Measurements, measurement => Math.Abs(measurement.X - 224) <= 3 && Math.Abs(measurement.Y - 104) <= 3);
        Assert.True(extraction.RejectedByTexture >= 1);
    }

    private static void FillBackground(byte[] buffer, int width, int height, int stride, byte red, byte green, byte blue)
    {
        for (var y = 0; y < height; y++)
        {
            var rowStart = y * stride;
            for (var x = 0; x < width; x++)
            {
                var offset = rowStart + (x * 4);
                buffer[offset] = blue;
                buffer[offset + 1] = green;
                buffer[offset + 2] = red;
                buffer[offset + 3] = 255;
            }
        }
    }

    private static void FillGradientBackground(byte[] buffer, int width, int height, int stride)
    {
        for (var y = 0; y < height; y++)
        {
            var rowStart = y * stride;
            var blend = y / (float)Math.Max(1, height - 1);
            var blue = (byte)Math.Clamp((int)Math.Round(220 + (blend * 18)), 0, 255);
            var green = (byte)Math.Clamp((int)Math.Round(195 + (blend * 20)), 0, 255);
            var red = (byte)Math.Clamp((int)Math.Round(160 + (blend * 18)), 0, 255);

            for (var x = 0; x < width; x++)
            {
                var offset = rowStart + (x * 4);
                buffer[offset] = blue;
                buffer[offset + 1] = green;
                buffer[offset + 2] = red;
                buffer[offset + 3] = 255;
            }
        }
    }

    private static void DrawSquare(byte[] buffer, int width, int height, int stride, int centerX, int centerY, int radius, byte red, byte green, byte blue)
    {
        var left = Math.Max(0, centerX - radius);
        var right = Math.Min(width - 1, centerX + radius);
        var top = Math.Max(0, centerY - radius);
        var bottom = Math.Min(height - 1, centerY + radius);

        for (var y = top; y <= bottom; y++)
        {
            var rowStart = y * stride;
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

    private static Mat CreateGradientGrayFrame(int width, int height, byte topValue, byte bottomValue)
    {
        var buffer = new byte[width * height];

        for (var y = 0; y < height; y++)
        {
            var blend = y / (float)Math.Max(1, height - 1);
            var value = (byte)Math.Clamp((int)Math.Round(topValue + ((bottomValue - topValue) * blend)), 0, 255);
            for (var x = 0; x < width; x++)
            {
                buffer[(y * width) + x] = value;
            }
        }

        using var fromBuffer = Mat.FromPixelData(height, width, MatType.CV_8UC1, buffer);
        return fromBuffer.Clone();
    }

    private static string ResolveRepositoryAssetPath(string fileName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            var candidatePath = Path.Combine(directory.FullName, fileName);
            if (File.Exists(candidatePath))
            {
                return candidatePath;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Could not locate repository asset '{fileName}'.");
    }
}
