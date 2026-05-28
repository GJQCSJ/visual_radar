using OpenCvSharp;
using VisualRadarOverlay.Tracking;

namespace VisualRadarOverlay.Vision;

public sealed class CandidateExtractionResult : IDisposable
{
    public CandidateExtractionResult(
        IReadOnlyList<Measurement> measurements,
        Mat binaryMask,
        Mat edgeMap,
        Mat candidateOverlay,
        double thresholdValue,
        int rejectedByArea,
        int rejectedByShape,
        int rejectedByStructure,
        int rejectedByScore)
    {
        Measurements = measurements;
        BinaryMask = binaryMask;
        EdgeMap = edgeMap;
        CandidateOverlay = candidateOverlay;
        ThresholdValue = thresholdValue;
        RejectedByArea = rejectedByArea;
        RejectedByShape = rejectedByShape;
        RejectedByStructure = rejectedByStructure;
        RejectedByScore = rejectedByScore;
    }

    public IReadOnlyList<Measurement> Measurements { get; }

    public Mat BinaryMask { get; }

    public Mat EdgeMap { get; }

    public Mat CandidateOverlay { get; }

    public double ThresholdValue { get; }

    public int RejectedByArea { get; }

    public int RejectedByShape { get; }

    public int RejectedByStructure { get; }

    public int RejectedByScore { get; }

    public void Dispose()
    {
        BinaryMask.Dispose();
        EdgeMap.Dispose();
        CandidateOverlay.Dispose();
    }
}
