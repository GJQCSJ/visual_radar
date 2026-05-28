using OpenCvSharp;

namespace VisualRadarOverlay.Vision;

public sealed class GmcEstimator : IDisposable
{
    private const float OpticalFlowErrorThreshold = 25f;
    private const float ForwardBackwardTolerancePixels = 2.25f;
    private readonly GmcFeatureBalancer _featureBalancer;
    private readonly DynamicSuppressionMap _dynamicSuppressionMap;

    public GmcEstimator(
        GmcFeatureBalancer? featureBalancer = null,
        DynamicSuppressionMap? dynamicSuppressionMap = null)
    {
        _featureBalancer = featureBalancer ?? new GmcFeatureBalancer();
        _dynamicSuppressionMap = dynamicSuppressionMap ?? new DynamicSuppressionMap();
    }

    public GmcResult Estimate(Mat? previousGray, Mat currentGray)
    {
        if (previousGray is null || previousGray.Empty() || previousGray.Size() != currentGray.Size())
        {
            return CreateFallbackResidual(previousGray, currentGray, hasReferenceFrame: previousGray is not null, matchedFeatures: 0, inlierCount: 0, outlierCount: 0);
        }

        using var priorSuppressionMask = _dynamicSuppressionMap.CreateBinaryMask(currentGray.Size());
        var rawCorners = Cv2.GoodFeaturesToTrack(previousGray, 480, 0.01, 6, null!, 3, false, 0.04);
        var balancedCorners = _featureBalancer.Select(rawCorners, currentGray.Size(), priorSuppressionMask);

        if (balancedCorners.Length < 8)
        {
            return CreateFallbackResidual(previousGray, currentGray, hasReferenceFrame: true, matchedFeatures: balancedCorners.Length, inlierCount: 0, outlierCount: 0);
        }

        var matches = TrackMatches(previousGray, currentGray, balancedCorners);
        if (matches.PreviousPoints.Count < 8)
        {
            return CreateFallbackResidual(previousGray, currentGray, hasReferenceFrame: true, matchedFeatures: matches.PreviousPoints.Count, inlierCount: 0, outlierCount: 0);
        }

        using var initialModel = EstimateAffine(matches.PreviousPoints, matches.CurrentPoints);
        if (!initialModel.Success)
        {
            return CreateFallbackResidual(previousGray, currentGray, hasReferenceFrame: true, matchedFeatures: matches.PreviousPoints.Count, inlierCount: 0, outlierCount: matches.PreviousPoints.Count);
        }

        using var immediateOutlierMask = _dynamicSuppressionMap.CreatePointMask(currentGray.Size(), initialModel.OutlierPoints, radius: 10);
        var refinedMatches = FilterMatches(matches, priorSuppressionMask, immediateOutlierMask);
        using var finalModel = refinedMatches.PreviousPoints.Count >= 8
            ? EstimateAffine(refinedMatches.PreviousPoints, refinedMatches.CurrentPoints)
            : AffineEstimate.Failed();

        var effectiveModel = finalModel.Success ? finalModel : initialModel;
        _dynamicSuppressionMap.Update(currentGray.Size(), effectiveModel.OutlierPoints, effectiveModel.InlierPoints);

        var residual = new Mat();
        var alignedPrevious = new Mat();
        Cv2.WarpAffine(previousGray, alignedPrevious, effectiveModel.Affine!, currentGray.Size(), InterpolationFlags.Linear, BorderTypes.Reflect101);
        Cv2.Absdiff(alignedPrevious, currentGray, residual);

        return new GmcResult(
            alignedPrevious,
            residual,
            _dynamicSuppressionMap.CreateBinaryMask(currentGray.Size()),
            hasReferenceFrame: true,
            usedFallbackResidual: false,
            matchedFeatureCount: matches.PreviousPoints.Count,
            inlierCount: effectiveModel.InlierPoints.Count,
            outlierCount: effectiveModel.OutlierPoints.Count);
    }

    public void Dispose()
    {
    }

    private static TrackedMatches TrackMatches(Mat previousGray, Mat currentGray, Point2f[] previousCorners)
    {
        using var previousCornersInput = InputArray.Create(previousCorners);
        using var forwardCornersMat = new Mat();
        using var forwardStatusMat = new Mat();
        using var forwardErrorsMat = new Mat();

        Cv2.CalcOpticalFlowPyrLK(
            previousGray,
            currentGray,
            previousCornersInput,
            InputOutputArray.Create(forwardCornersMat),
            OutputArray.Create(forwardStatusMat),
            OutputArray.Create(forwardErrorsMat),
            new Size(21, 21),
            3,
            new TermCriteria(CriteriaTypes.Count | CriteriaTypes.Eps, 30, 0.01),
            OpticalFlowFlags.None,
            1e-4);

        forwardCornersMat.GetArray(out Point2f[] forwardCorners);
        forwardStatusMat.GetArray(out byte[] forwardStatus);
        forwardErrorsMat.GetArray(out float[] forwardErrors);

        var previousForward = new List<Point2f>(previousCorners.Length);
        var currentForward = new List<Point2f>(previousCorners.Length);

        for (var i = 0; i < previousCorners.Length; i++)
        {
            if (forwardStatus[i] == 0 || forwardErrors[i] > OpticalFlowErrorThreshold)
            {
                continue;
            }

            previousForward.Add(previousCorners[i]);
            currentForward.Add(forwardCorners[i]);
        }

        if (currentForward.Count == 0)
        {
            return new TrackedMatches([], []);
        }

        var currentForwardArray = currentForward.ToArray();
        using var currentForwardInput = InputArray.Create(currentForwardArray);
        using var backwardCornersMat = new Mat();
        using var backwardStatusMat = new Mat();
        using var backwardErrorsMat = new Mat();

        Cv2.CalcOpticalFlowPyrLK(
            currentGray,
            previousGray,
            currentForwardInput,
            InputOutputArray.Create(backwardCornersMat),
            OutputArray.Create(backwardStatusMat),
            OutputArray.Create(backwardErrorsMat),
            new Size(21, 21),
            3,
            new TermCriteria(CriteriaTypes.Count | CriteriaTypes.Eps, 30, 0.01),
            OpticalFlowFlags.None,
            1e-4);

        backwardCornersMat.GetArray(out Point2f[] backwardCorners);
        backwardStatusMat.GetArray(out byte[] backwardStatus);
        backwardErrorsMat.GetArray(out float[] backwardErrors);

        var previousMatched = new List<Point2f>(currentForward.Count);
        var currentMatched = new List<Point2f>(currentForward.Count);
        var toleranceSquared = ForwardBackwardTolerancePixels * ForwardBackwardTolerancePixels;

        for (var i = 0; i < currentForward.Count; i++)
        {
            if (backwardStatus[i] == 0 || backwardErrors[i] > OpticalFlowErrorThreshold)
            {
                continue;
            }

            var dx = backwardCorners[i].X - previousForward[i].X;
            var dy = backwardCorners[i].Y - previousForward[i].Y;
            var driftSquared = (dx * dx) + (dy * dy);
            if (driftSquared > toleranceSquared)
            {
                continue;
            }

            previousMatched.Add(previousForward[i]);
            currentMatched.Add(currentForward[i]);
        }

        return new TrackedMatches(previousMatched, currentMatched);
    }

    private static AffineEstimate EstimateAffine(IReadOnlyList<Point2f> previousPoints, IReadOnlyList<Point2f> currentPoints)
    {
        using var previousInput = InputArray.Create(previousPoints.ToArray());
        using var currentInput = InputArray.Create(currentPoints.ToArray());
        using var inliers = new Mat();
        var affine = Cv2.EstimateAffinePartial2D(
            previousInput,
            currentInput,
            OutputArray.Create(inliers),
            RobustEstimationAlgorithms.RANSAC,
            2.5,
            2000,
            0.99,
            10);

        if (affine is null || affine.Empty())
        {
            affine?.Dispose();
            return AffineEstimate.Failed();
        }

        var inlierPoints = new List<Point2f>(previousPoints.Count);
        var outlierPoints = new List<Point2f>(previousPoints.Count);

        for (var i = 0; i < currentPoints.Count; i++)
        {
            if (inliers.At<byte>(i, 0) != 0)
            {
                inlierPoints.Add(currentPoints[i]);
            }
            else
            {
                outlierPoints.Add(currentPoints[i]);
            }
        }

        return new AffineEstimate(affine, inlierPoints, outlierPoints);
    }

    private static TrackedMatches FilterMatches(TrackedMatches matches, Mat priorSuppressionMask, Mat immediateOutlierMask)
    {
        var previousFiltered = new List<Point2f>(matches.PreviousPoints.Count);
        var currentFiltered = new List<Point2f>(matches.CurrentPoints.Count);

        for (var i = 0; i < matches.CurrentPoints.Count; i++)
        {
            var current = matches.CurrentPoints[i];
            var x = Math.Clamp((int)MathF.Round(current.X), 0, immediateOutlierMask.Cols - 1);
            var y = Math.Clamp((int)MathF.Round(current.Y), 0, immediateOutlierMask.Rows - 1);

            if (priorSuppressionMask.At<byte>(y, x) > 0 || immediateOutlierMask.At<byte>(y, x) > 0)
            {
                continue;
            }

            previousFiltered.Add(matches.PreviousPoints[i]);
            currentFiltered.Add(current);
        }

        return new TrackedMatches(previousFiltered, currentFiltered);
    }

    private GmcResult CreateFallbackResidual(Mat? previousGray, Mat currentGray, bool hasReferenceFrame, int matchedFeatures, int inlierCount, int outlierCount)
    {
        var residual = new Mat();
        Mat alignedPrevious;

        if (previousGray is null || previousGray.Empty() || previousGray.Size() != currentGray.Size())
        {
            residual = Mat.Zeros(currentGray.Size(), MatType.CV_8UC1);
            alignedPrevious = Mat.Zeros(currentGray.Size(), MatType.CV_8UC1);
        }
        else
        {
            Cv2.Absdiff(previousGray, currentGray, residual);
            alignedPrevious = previousGray.Clone();
        }

        return new GmcResult(
            alignedPrevious,
            residual,
            _dynamicSuppressionMap.CreateBinaryMask(currentGray.Size()),
            hasReferenceFrame,
            usedFallbackResidual: true,
            matchedFeatures,
            inlierCount,
            outlierCount);
    }

    private sealed record TrackedMatches(IReadOnlyList<Point2f> PreviousPoints, IReadOnlyList<Point2f> CurrentPoints);

    private sealed class AffineEstimate : IDisposable
    {
        public AffineEstimate(Mat? affine, IReadOnlyList<Point2f> inlierPoints, IReadOnlyList<Point2f> outlierPoints)
        {
            Affine = affine;
            InlierPoints = inlierPoints;
            OutlierPoints = outlierPoints;
        }

        public Mat? Affine { get; }

        public IReadOnlyList<Point2f> InlierPoints { get; }

        public IReadOnlyList<Point2f> OutlierPoints { get; }

        public static AffineEstimate Failed()
        {
            return new AffineEstimate(null, [], []);
        }

        public bool Success => Affine is not null && !Affine.Empty();

        public void Dispose()
        {
            Affine?.Dispose();
        }
    }
}

public sealed class GmcResult : IDisposable
{
    public GmcResult(
        Mat alignedPrevious,
        Mat residual,
        Mat suppressionMask,
        bool hasReferenceFrame,
        bool usedFallbackResidual,
        int matchedFeatureCount,
        int inlierCount,
        int outlierCount)
    {
        AlignedPrevious = alignedPrevious;
        Residual = residual;
        SuppressionMask = suppressionMask;
        HasReferenceFrame = hasReferenceFrame;
        UsedFallbackResidual = usedFallbackResidual;
        MatchedFeatureCount = matchedFeatureCount;
        InlierCount = inlierCount;
        OutlierCount = outlierCount;
    }

    public Mat AlignedPrevious { get; }

    public Mat Residual { get; }

    public Mat SuppressionMask { get; }

    public bool HasReferenceFrame { get; }

    public bool UsedFallbackResidual { get; }

    public int MatchedFeatureCount { get; }

    public int InlierCount { get; }

    public int OutlierCount { get; }

    public void Dispose()
    {
        AlignedPrevious.Dispose();
        Residual.Dispose();
        SuppressionMask.Dispose();
    }
}
