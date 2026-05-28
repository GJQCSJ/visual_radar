using OpenCvSharp;
using VisualRadarOverlay.Tracking;

namespace VisualRadarOverlay.Vision;

public sealed class MicroTargetLocalizer
{
    private readonly Size _kernelSize;
    private readonly float _minScore;
    private readonly float _minContrast;
    private readonly float _maxEdgeDensity;
    private readonly int _maxCandidates;
    private readonly int _maxCandidatesPerCell;
    private readonly int _dedupeRadiusPixels;
    private readonly int _localMaxWindowSize;
    private readonly int _gridCellSizePixels;
    private readonly float _contrastScoreClamp;
    private readonly float _motionScoreClamp;
    private readonly float _motionWeight;
    private readonly float _maxTextureStdDev;
    private readonly float _motionTextureRelief;

    public MicroTargetLocalizer(
        int kernelSize = 5,
        float minScore = 0.10f,
        float minContrast = 6.5f,
        float maxEdgeDensity = 0.12f,
        int maxCandidates = 32,
        int maxCandidatesPerCell = 4,
        int dedupeRadiusPixels = 10,
        int localMaxWindowSize = 3,
        int gridCellSizePixels = 160,
        float contrastScoreClamp = 28f,
        float motionScoreClamp = 32f,
        float motionWeight = 0.45f,
        float maxTextureStdDev = 10.5f,
        float motionTextureRelief = 12f)
    {
        _kernelSize = new Size(kernelSize, kernelSize);
        _minScore = minScore;
        _minContrast = minContrast;
        _maxEdgeDensity = maxEdgeDensity;
        _maxCandidates = maxCandidates;
        _maxCandidatesPerCell = maxCandidatesPerCell;
        _dedupeRadiusPixels = dedupeRadiusPixels;
        _localMaxWindowSize = localMaxWindowSize;
        _gridCellSizePixels = Math.Max(32, gridCellSizePixels);
        _contrastScoreClamp = Math.Max(1f, contrastScoreClamp);
        _motionScoreClamp = Math.Max(1f, motionScoreClamp);
        _motionWeight = Math.Clamp(motionWeight, 0f, 0.8f);
        _maxTextureStdDev = Math.Max(1f, maxTextureStdDev);
        _motionTextureRelief = Math.Max(0f, motionTextureRelief);
    }

    public MicroTargetExtractionResult Extract(
        Mat grayFrame,
        long timestamp,
        IReadOnlyList<Measurement> existingMeasurements,
        Mat? motionResidual = null,
        bool useMotionCue = false)
    {
        using var kernel = Cv2.GetStructuringElement(MorphShapes.Ellipse, _kernelSize);
        using var blackHat = new Mat();
        using var dilateKernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(_localMaxWindowSize, _localMaxWindowSize));
        using var dilated = new Mat();
        using var localMaxMask = new Mat();
        using var thresholdMask = new Mat();
        using var edgeMap = BuildEdgeMap(grayFrame);

        Cv2.MorphologyEx(grayFrame, blackHat, MorphTypes.BlackHat, kernel);
        var scoreMap = NormalizeTo8U(blackHat);
        Cv2.Dilate(scoreMap, dilated, dilateKernel);
        Cv2.Compare(scoreMap, dilated, localMaxMask, CmpTypes.EQ);

        Cv2.MeanStdDev(scoreMap, out var mean, out var stddev);
        var thresholdValue = Math.Max(14d, mean.Val0 + (1.05d * stddev.Val0));
        Cv2.Threshold(scoreMap, thresholdMask, thresholdValue, 255, ThresholdTypes.Binary);
        Cv2.BitwiseAnd(localMaxMask, thresholdMask, localMaxMask);

        var candidateOverlay = grayFrame.Clone();
        var acceptedCandidates = new List<MicroCandidate>();
        var rejectedByContrast = 0;
        var rejectedByStructure = 0;
        var rejectedByTexture = 0;
        var rejectedByDuplicate = 0;

        using var pointsMat = new Mat();
        Cv2.FindNonZero(localMaxMask, pointsMat);
        Point[] points;
        if (pointsMat.Empty())
        {
            points = [];
        }
        else
        {
            pointsMat.GetArray(out points);
        }
        if (points is not null)
        {
            foreach (var point in points)
            {
                var score = scoreMap.At<byte>(point.Y, point.X) / 255f;
                if (score < _minScore)
                {
                    continue;
                }

                var localContrast = ComputeDarkLocalContrast(grayFrame, point, innerRadius: 1, outerRadius: 4);
                if (localContrast < _minContrast)
                {
                    rejectedByContrast++;
                    DrawCandidate(candidateOverlay, point, new Scalar(112), radius: 2);
                    continue;
                }

                var motionScore = useMotionCue && motionResidual is not null && !motionResidual.Empty()
                    ? ComputeLocalMotionScore(motionResidual, point, radius: 1)
                    : 0f;

                var edgeDensity = ComputeLocalEdgeDensity(edgeMap, point, radius: 4);
                if (edgeDensity > _maxEdgeDensity)
                {
                    rejectedByStructure++;
                    DrawCandidate(candidateOverlay, point, new Scalar(112), radius: 2);
                    continue;
                }

                var textureStdDev = ComputeLocalTextureStdDev(grayFrame, point, innerRadius: 2, outerRadius: 10);
                var allowedTextureStdDev = _maxTextureStdDev + (motionScore * _motionTextureRelief);
                if (textureStdDev > allowedTextureStdDev)
                {
                    rejectedByTexture++;
                    DrawCandidate(candidateOverlay, point, new Scalar(96), radius: 2);
                    continue;
                }

                if (IsNearExisting(existingMeasurements, point))
                {
                    rejectedByDuplicate++;
                    DrawCandidate(candidateOverlay, point, new Scalar(112), radius: 2);
                    continue;
                }

                var contrastScore = Math.Clamp(localContrast / _contrastScoreClamp, 0f, 1f);
                var baseWeight = 1f - _motionWeight;
                var baseScore = (score * 0.45f) + (contrastScore * 0.55f);
                var quality = useMotionCue
                    ? Math.Clamp((baseScore * baseWeight) + (motionScore * _motionWeight), 0f, 1f)
                    : Math.Clamp(baseScore, 0f, 1f);

                acceptedCandidates.Add(new MicroCandidate(
                    point,
                    score,
                    localContrast,
                    motionScore,
                    quality));
            }
        }

        var selectedCandidates = SelectCandidates(acceptedCandidates);
        var selectedPointKeys = new HashSet<long>(selectedCandidates.Select(candidate => ToPointKey(candidate.Point)));

        foreach (var candidate in acceptedCandidates)
        {
            var isSelected = selectedPointKeys.Contains(ToPointKey(candidate.Point));
            DrawCandidate(candidateOverlay, candidate.Point, isSelected ? new Scalar(255) : new Scalar(168), isSelected ? 3 : 2);
        }

        var measurements = selectedCandidates
            .Select(candidate => new Measurement(
                X: candidate.Point.X,
                Y: candidate.Point.Y,
                Score: candidate.Quality,
                Area: 1f,
                Width: 3f,
                Height: 3f,
                Timestamp: timestamp))
            .ToArray();

        return new MicroTargetExtractionResult(
            measurements,
            scoreMap,
            candidateOverlay,
            thresholdValue,
            rejectedByContrast,
            rejectedByStructure,
            rejectedByTexture,
            rejectedByDuplicate,
            acceptedCandidates.Count);
    }

    private static Mat BuildEdgeMap(Mat grayFrame)
    {
        using var blurred = new Mat();
        var edgeMap = new Mat();
        Cv2.GaussianBlur(grayFrame, blurred, new Size(3, 3), 0);
        Cv2.Canny(blurred, edgeMap, 48, 132, 3, false);
        return edgeMap;
    }

    private float ComputeDarkLocalContrast(Mat grayFrame, Point center, int innerRadius, int outerRadius)
    {
        var sum = 0f;
        var count = 0;

        var innerLeft = Math.Max(0, center.X - innerRadius);
        var innerTop = Math.Max(0, center.Y - innerRadius);
        var innerRight = Math.Min(grayFrame.Cols - 1, center.X + innerRadius);
        var innerBottom = Math.Min(grayFrame.Rows - 1, center.Y + innerRadius);

        var outerLeft = Math.Max(0, center.X - outerRadius);
        var outerTop = Math.Max(0, center.Y - outerRadius);
        var outerRight = Math.Min(grayFrame.Cols - 1, center.X + outerRadius);
        var outerBottom = Math.Min(grayFrame.Rows - 1, center.Y + outerRadius);

        for (var y = outerTop; y <= outerBottom; y++)
        {
            for (var x = outerLeft; x <= outerRight; x++)
            {
                if (x >= innerLeft && x <= innerRight && y >= innerTop && y <= innerBottom)
                {
                    continue;
                }

                sum += grayFrame.At<byte>(y, x);
                count++;
            }
        }

        if (count == 0)
        {
            return 0f;
        }

        var centerValue = grayFrame.At<byte>(center.Y, center.X);
        return (sum / count) - centerValue;
    }

    private static double ComputeLocalEdgeDensity(Mat edgeMap, Point center, int radius)
    {
        var left = Math.Max(0, center.X - radius);
        var top = Math.Max(0, center.Y - radius);
        var right = Math.Min(edgeMap.Cols, center.X + radius + 1);
        var bottom = Math.Min(edgeMap.Rows, center.Y + radius + 1);
        var rect = new Rect(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));

        using var roi = new Mat(edgeMap, rect);
        return Cv2.CountNonZero(roi) / (double)(rect.Width * rect.Height);
    }

    private static float ComputeLocalTextureStdDev(Mat grayFrame, Point center, int innerRadius, int outerRadius)
    {
        var innerLeft = Math.Max(0, center.X - innerRadius);
        var innerTop = Math.Max(0, center.Y - innerRadius);
        var innerRight = Math.Min(grayFrame.Cols - 1, center.X + innerRadius);
        var innerBottom = Math.Min(grayFrame.Rows - 1, center.Y + innerRadius);

        var outerLeft = Math.Max(0, center.X - outerRadius);
        var outerTop = Math.Max(0, center.Y - outerRadius);
        var outerRight = Math.Min(grayFrame.Cols - 1, center.X + outerRadius);
        var outerBottom = Math.Min(grayFrame.Rows - 1, center.Y + outerRadius);

        double sum = 0;
        double sumSquares = 0;
        var count = 0;

        for (var y = outerTop; y <= outerBottom; y++)
        {
            for (var x = outerLeft; x <= outerRight; x++)
            {
                if (x >= innerLeft && x <= innerRight && y >= innerTop && y <= innerBottom)
                {
                    continue;
                }

                var value = grayFrame.At<byte>(y, x);
                sum += value;
                sumSquares += value * value;
                count++;
            }
        }

        if (count <= 1)
        {
            return 0f;
        }

        var mean = sum / count;
        var variance = Math.Max(0d, (sumSquares / count) - (mean * mean));
        return (float)Math.Sqrt(variance);
    }

    private float ComputeLocalMotionScore(Mat motionResidual, Point center, int radius)
    {
        var left = Math.Max(0, center.X - radius);
        var top = Math.Max(0, center.Y - radius);
        var right = Math.Min(motionResidual.Cols - 1, center.X + radius);
        var bottom = Math.Min(motionResidual.Rows - 1, center.Y + radius);

        byte maxValue = 0;
        for (var y = top; y <= bottom; y++)
        {
            for (var x = left; x <= right; x++)
            {
                var value = motionResidual.At<byte>(y, x);
                if (value > maxValue)
                {
                    maxValue = value;
                }
            }
        }

        return Math.Clamp(maxValue / _motionScoreClamp, 0f, 1f);
    }

    private bool IsNearExisting(IReadOnlyList<Measurement> existingMeasurements, Point point)
    {
        var maxDistanceSquared = _dedupeRadiusPixels * _dedupeRadiusPixels;

        foreach (var measurement in existingMeasurements)
        {
            var dx = measurement.X - point.X;
            var dy = measurement.Y - point.Y;
            if ((dx * dx) + (dy * dy) <= maxDistanceSquared)
            {
                return true;
            }
        }

        return false;
    }

    private IReadOnlyList<MicroCandidate> SelectCandidates(IReadOnlyList<MicroCandidate> candidates)
    {
        if (candidates.Count == 0)
        {
            return [];
        }

        var grouped = new Dictionary<(int CellX, int CellY), List<MicroCandidate>>();
        foreach (var candidate in candidates.OrderByDescending(candidate => candidate.Quality).ThenByDescending(candidate => candidate.Score))
        {
            var key = (candidate.Point.X / _gridCellSizePixels, candidate.Point.Y / _gridCellSizePixels);
            if (!grouped.TryGetValue(key, out var bucket))
            {
                bucket = [];
                grouped[key] = bucket;
            }

            bucket.Add(candidate);
        }

        var orderedKeys = grouped.Keys
            .OrderBy(key => key.CellY)
            .ThenBy(key => key.CellX)
            .ToArray();

        var selected = new List<MicroCandidate>(Math.Min(_maxCandidates, candidates.Count));
        var selectedKeys = new HashSet<long>();

        for (var rank = 0; selected.Count < _maxCandidates; rank++)
        {
            var addedInRound = false;

            foreach (var key in orderedKeys)
            {
                var bucket = grouped[key];
                if (rank >= bucket.Count || rank >= _maxCandidatesPerCell)
                {
                    continue;
                }

                var candidate = bucket[rank];
                if (!selectedKeys.Add(ToPointKey(candidate.Point)))
                {
                    continue;
                }

                selected.Add(candidate);
                addedInRound = true;
                if (selected.Count >= _maxCandidates)
                {
                    break;
                }
            }

            if (!addedInRound)
            {
                break;
            }
        }

        if (selected.Count < _maxCandidates)
        {
            foreach (var candidate in candidates.OrderByDescending(candidate => candidate.Quality).ThenByDescending(candidate => candidate.Score))
            {
                if (!selectedKeys.Add(ToPointKey(candidate.Point)))
                {
                    continue;
                }

                selected.Add(candidate);
                if (selected.Count >= _maxCandidates)
                {
                    break;
                }
            }
        }

        return selected
            .OrderByDescending(candidate => candidate.Quality)
            .ThenByDescending(candidate => candidate.Score)
            .ToArray();
    }

    private static long ToPointKey(Point point)
    {
        return ((long)point.X << 32) | (uint)point.Y;
    }

    private static void DrawCandidate(Mat overlay, Point point, Scalar color, int radius)
    {
        Cv2.Circle(overlay, point, radius, color, 1, LineTypes.Link8);
        Cv2.Line(overlay, new Point(point.X - 2, point.Y), new Point(point.X + 2, point.Y), color, 1);
        Cv2.Line(overlay, new Point(point.X, point.Y - 2), new Point(point.X, point.Y + 2), color, 1);
    }

    private static Mat NormalizeTo8U(Mat source)
    {
        var destination = new Mat();
        Cv2.Normalize(source, destination, 0, 255, NormTypes.MinMax, (int)MatType.CV_8UC1);
        return destination;
    }

    private readonly record struct MicroCandidate(Point Point, float Score, float LocalContrast, float MotionScore, float Quality);
}

public sealed class MicroTargetExtractionResult : IDisposable
{
    public MicroTargetExtractionResult(
        IReadOnlyList<Measurement> measurements,
        Mat scoreMap,
        Mat candidateOverlay,
        double thresholdValue,
        int rejectedByContrast,
        int rejectedByStructure,
        int rejectedByTexture,
        int rejectedByDuplicate,
        int acceptedCandidateCount)
    {
        Measurements = measurements;
        ScoreMap = scoreMap;
        CandidateOverlay = candidateOverlay;
        ThresholdValue = thresholdValue;
        RejectedByContrast = rejectedByContrast;
        RejectedByStructure = rejectedByStructure;
        RejectedByTexture = rejectedByTexture;
        RejectedByDuplicate = rejectedByDuplicate;
        AcceptedCandidateCount = acceptedCandidateCount;
    }

    public IReadOnlyList<Measurement> Measurements { get; }

    public Mat ScoreMap { get; }

    public Mat CandidateOverlay { get; }

    public double ThresholdValue { get; }

    public int RejectedByContrast { get; }

    public int RejectedByStructure { get; }

    public int RejectedByTexture { get; }

    public int RejectedByDuplicate { get; }

    public int AcceptedCandidateCount { get; }

    public void Dispose()
    {
        ScoreMap.Dispose();
        CandidateOverlay.Dispose();
    }
}
