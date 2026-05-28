using OpenCvSharp;
using VisualRadarOverlay.Tracking;

namespace VisualRadarOverlay.Vision;

public sealed class DetectorScanResult : IDisposable
{
    public DetectorScanResult(IReadOnlyList<Measurement> measurements, DetectorMetrics metrics, DetectorDebugArtifacts debugArtifacts)
    {
        Measurements = measurements;
        Metrics = metrics;
        DebugArtifacts = debugArtifacts;
    }

    public IReadOnlyList<Measurement> Measurements { get; }

    public DetectorMetrics Metrics { get; }

    public DetectorDebugArtifacts DebugArtifacts { get; }

    public void Dispose()
    {
        DebugArtifacts.Dispose();
    }
}

public sealed record DetectorMetrics(
    int MatchedFeatures,
    int InlierCount,
    int OutlierCount,
    double ThresholdValue,
    int MeasurementCount,
    int MicroCandidateCount,
    int RejectedByShapeCount,
    int RejectedByStructureCount,
    bool UsedFallbackResidual);

public sealed class DetectorDebugArtifacts : IDisposable
{
    public DetectorDebugArtifacts(
        Mat gray,
        Mat alignedPrevious,
        Mat residual,
        Mat whiteTopHat,
        Mat blackHat,
        Mat scoreMap,
        Mat binaryMask,
        Mat edgeMap,
        Mat candidateOverlay,
        Mat microScoreMap,
        Mat microCandidateOverlay,
        Mat gmcSuppressionMask,
        Mat scoreSuppressionHeatmap,
        string summary)
    {
        Gray = gray;
        AlignedPrevious = alignedPrevious;
        Residual = residual;
        WhiteTopHat = whiteTopHat;
        BlackHat = blackHat;
        ScoreMap = scoreMap;
        BinaryMask = binaryMask;
        EdgeMap = edgeMap;
        CandidateOverlay = candidateOverlay;
        MicroScoreMap = microScoreMap;
        MicroCandidateOverlay = microCandidateOverlay;
        GmcSuppressionMask = gmcSuppressionMask;
        ScoreSuppressionHeatmap = scoreSuppressionHeatmap;
        Summary = summary;
    }

    public Mat Gray { get; }

    public Mat AlignedPrevious { get; }

    public Mat Residual { get; }

    public Mat WhiteTopHat { get; }

    public Mat BlackHat { get; }

    public Mat ScoreMap { get; }

    public Mat BinaryMask { get; }

    public Mat EdgeMap { get; }

    public Mat CandidateOverlay { get; }

    public Mat MicroScoreMap { get; }

    public Mat MicroCandidateOverlay { get; }

    public Mat GmcSuppressionMask { get; }

    public Mat ScoreSuppressionHeatmap { get; }

    public string Summary { get; }

    public void Dispose()
    {
        Gray.Dispose();
        AlignedPrevious.Dispose();
        Residual.Dispose();
        WhiteTopHat.Dispose();
        BlackHat.Dispose();
        ScoreMap.Dispose();
        BinaryMask.Dispose();
        EdgeMap.Dispose();
        CandidateOverlay.Dispose();
        MicroScoreMap.Dispose();
        MicroCandidateOverlay.Dispose();
        GmcSuppressionMask.Dispose();
        ScoreSuppressionHeatmap.Dispose();
    }
}
