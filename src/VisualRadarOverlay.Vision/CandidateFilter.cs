using OpenCvSharp;
using VisualRadarOverlay.Tracking;

namespace VisualRadarOverlay.Vision;

public sealed class CandidateFilter
{
    private readonly float _minArea;
    private readonly float _maxArea;
    private readonly float _minScore;
    private readonly float _maxAspectRatio;
    private readonly float _maxSurroundingEdgeDensity;
    private readonly int _contextMarginPixels;

    public CandidateFilter(
        float minArea = 2f,
        float maxArea = 196f,
        float minScore = 0.08f,
        float maxAspectRatio = 3.5f,
        float maxSurroundingEdgeDensity = 0.18f,
        int contextMarginPixels = 3)
    {
        _minArea = minArea;
        _maxArea = maxArea;
        _minScore = minScore;
        _maxAspectRatio = maxAspectRatio;
        _maxSurroundingEdgeDensity = maxSurroundingEdgeDensity;
        _contextMarginPixels = contextMarginPixels;
    }

    public CandidateExtractionResult Extract(Mat scoreMap, Mat grayFrame, float downsampleScale, long timestamp)
    {
        Cv2.MeanStdDev(scoreMap, out var mean, out var stddev);
        var thresholdValue = Math.Max(12d, mean.Val0 + (1.2d * stddev.Val0));

        var binaryMask = new Mat();
        Cv2.Threshold(scoreMap, binaryMask, thresholdValue, 255, ThresholdTypes.Binary);
        using var edgeMap = BuildEdgeMap(grayFrame);
        var candidateOverlay = grayFrame.Clone();

        using var labels = new Mat();
        using var stats = new Mat();
        using var centroids = new Mat();
        var labelCount = Cv2.ConnectedComponentsWithStats(binaryMask, labels, stats, centroids);
        var measurements = new List<Measurement>();
        var rejectedByArea = 0;
        var rejectedByShape = 0;
        var rejectedByStructure = 0;
        var rejectedByScore = 0;

        for (var label = 1; label < labelCount; label++)
        {
            var area = stats.At<int>(label, (int)ConnectedComponentsTypes.Area);
            if (area < _minArea || area > _maxArea)
            {
                rejectedByArea++;
                continue;
            }

            var left = stats.At<int>(label, (int)ConnectedComponentsTypes.Left);
            var top = stats.At<int>(label, (int)ConnectedComponentsTypes.Top);
            var width = stats.At<int>(label, (int)ConnectedComponentsTypes.Width);
            var height = stats.At<int>(label, (int)ConnectedComponentsTypes.Height);
            var x = (float)centroids.At<double>(label, 0);
            var y = (float)centroids.At<double>(label, 1);
            var score = scoreMap.At<byte>(Math.Clamp((int)MathF.Round(y), 0, scoreMap.Rows - 1), Math.Clamp((int)MathF.Round(x), 0, scoreMap.Cols - 1)) / 255f;
            var aspectRatio = Math.Max(width, height) / (float)Math.Max(1, Math.Min(width, height));
            var candidateRect = new Rect(left, top, width, height);
            var surroundingEdgeDensity = ComputeSurroundingEdgeDensity(edgeMap, candidateRect);

            if (aspectRatio > _maxAspectRatio)
            {
                rejectedByShape++;
                DrawCandidate(candidateOverlay, candidateRect, x, y, accepted: false);
                continue;
            }

            if (surroundingEdgeDensity > _maxSurroundingEdgeDensity)
            {
                rejectedByStructure++;
                DrawCandidate(candidateOverlay, candidateRect, x, y, accepted: false);
                continue;
            }

            if (score < _minScore)
            {
                rejectedByScore++;
                DrawCandidate(candidateOverlay, candidateRect, x, y, accepted: false);
                continue;
            }

            DrawCandidate(candidateOverlay, candidateRect, x, y, accepted: true);
            measurements.Add(new Measurement(
                X: x / downsampleScale,
                Y: y / downsampleScale,
                Score: Math.Clamp(score, 0f, 1f),
                Area: area / (downsampleScale * downsampleScale),
                Width: width / downsampleScale,
                Height: height / downsampleScale,
                Timestamp: timestamp));
        }

        return new CandidateExtractionResult(
            measurements,
            binaryMask,
            edgeMap.Clone(),
            candidateOverlay,
            thresholdValue,
            rejectedByArea,
            rejectedByShape,
            rejectedByStructure,
            rejectedByScore);
    }

    private static Mat BuildEdgeMap(Mat grayFrame)
    {
        using var blurred = new Mat();
        var edgeMap = new Mat();
        Cv2.GaussianBlur(grayFrame, blurred, new Size(3, 3), 0);
        Cv2.Canny(blurred, edgeMap, 48, 132, 3, false);
        return edgeMap;
    }

    private double ComputeSurroundingEdgeDensity(Mat edgeMap, Rect candidateRect)
    {
        var expandedRect = Inflate(candidateRect, _contextMarginPixels, edgeMap.Size());

        using var candidateRoi = new Mat(edgeMap, candidateRect);
        using var expandedRoi = new Mat(edgeMap, expandedRect);

        var candidateEdgePixels = Cv2.CountNonZero(candidateRoi);
        var expandedEdgePixels = Cv2.CountNonZero(expandedRoi);
        var ringArea = (expandedRect.Width * expandedRect.Height) - (candidateRect.Width * candidateRect.Height);
        if (ringArea <= 0)
        {
            return 0d;
        }

        return Math.Max(0, expandedEdgePixels - candidateEdgePixels) / (double)ringArea;
    }

    private static Rect Inflate(Rect rect, int margin, Size bounds)
    {
        var left = Math.Max(0, rect.Left - margin);
        var top = Math.Max(0, rect.Top - margin);
        var right = Math.Min(bounds.Width, rect.Right + margin);
        var bottom = Math.Min(bounds.Height, rect.Bottom + margin);
        return new Rect(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));
    }

    private static void DrawCandidate(Mat candidateOverlay, Rect rect, float x, float y, bool accepted)
    {
        var rectangleIntensity = accepted ? new Scalar(255) : new Scalar(112);
        var centerIntensity = accepted ? new Scalar(220) : new Scalar(160);
        Cv2.Rectangle(candidateOverlay, rect, rectangleIntensity, 1);
        Cv2.Circle(
            candidateOverlay,
            new Point(Math.Clamp((int)MathF.Round(x), 0, candidateOverlay.Cols - 1), Math.Clamp((int)MathF.Round(y), 0, candidateOverlay.Rows - 1)),
            1,
            centerIntensity,
            -1,
            LineTypes.Link8);
    }
}
