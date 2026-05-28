using OpenCvSharp;
using VisualRadarOverlay.Capture;
using VisualRadarOverlay.Tracking;

namespace VisualRadarOverlay.Vision;

public sealed class SmallTargetDetector : IDisposable
{
    private readonly GmcEstimator _gmcEstimator;
    private readonly MorphologyFusion _morphologyFusion;
    private readonly CandidateFilter _candidateFilter;
    private readonly MicroTargetLocalizer _microTargetLocalizer;
    private readonly SuppressionHeatmap _suppressionHeatmap;
    private readonly float _downsampleScale;
    private readonly Size _kernelSize;
    private Mat? _previousGray;

    public SmallTargetDetector(
        GmcEstimator gmcEstimator,
        MorphologyFusion morphologyFusion,
        CandidateFilter candidateFilter,
        MicroTargetLocalizer microTargetLocalizer,
        SuppressionHeatmap suppressionHeatmap,
        float downsampleScale = 0.5f,
        int morphologyKernelSize = 9)
    {
        _gmcEstimator = gmcEstimator;
        _morphologyFusion = morphologyFusion;
        _candidateFilter = candidateFilter;
        _microTargetLocalizer = microTargetLocalizer;
        _suppressionHeatmap = suppressionHeatmap;
        _downsampleScale = downsampleScale;
        _kernelSize = new Size(morphologyKernelSize, morphologyKernelSize);
    }

    public DetectorScanResult Scan(CaptureFrame frame)
    {
        using var bgra = Mat.FromPixelData(frame.Height, frame.Width, MatType.CV_8UC4, frame.Buffer, frame.Stride);
        using var gray = new Mat();
        using var currentSmallGray = new Mat();
        using var fullResidual = new Mat();
        using var whiteTopHat = new Mat();
        using var blackHat = new Mat();
        using var kernel = Cv2.GetStructuringElement(MorphShapes.Ellipse, _kernelSize);

        Cv2.CvtColor(bgra, gray, ColorConversionCodes.BGRA2GRAY);
        Cv2.Resize(gray, currentSmallGray, new Size(), _downsampleScale, _downsampleScale, InterpolationFlags.Area);
        Cv2.MorphologyEx(currentSmallGray, whiteTopHat, MorphTypes.TopHat, kernel);
        Cv2.MorphologyEx(currentSmallGray, blackHat, MorphTypes.BlackHat, kernel);

        using var gmc = _gmcEstimator.Estimate(_previousGray, currentSmallGray);
        using var scoreMap = _morphologyFusion.Combine(gmc.Residual, whiteTopHat, blackHat);
        _suppressionHeatmap.UpdateFromMask(gmc.SuppressionMask);
        _suppressionHeatmap.ApplyTo(scoreMap);
        Cv2.Resize(gmc.Residual, fullResidual, gray.Size(), 0, 0, InterpolationFlags.Linear);

        using var extraction = _candidateFilter.Extract(
            scoreMap,
            currentSmallGray,
            _downsampleScale,
            frame.CapturedAt.ToUnixTimeMilliseconds());
        using var microExtraction = _microTargetLocalizer.Extract(
            gray,
            frame.CapturedAt.ToUnixTimeMilliseconds(),
            extraction.Measurements,
            fullResidual,
            useMotionCue: gmc.HasReferenceFrame && !gmc.UsedFallbackResidual);

        using var scoreSuppressionHeatmap = _suppressionHeatmap.CreateDebugHeatmap();
        var mergedMeasurements = MergeMeasurements(extraction.Measurements, microExtraction.Measurements, maxMeasurements: 96);
        var microUsesMotionCue = gmc.HasReferenceFrame && !gmc.UsedFallbackResidual;
        var summary =
            $"matched_features={gmc.MatchedFeatureCount}\r\n" +
            $"inliers={gmc.InlierCount}\r\n" +
            $"outliers={gmc.OutlierCount}\r\n" +
            $"fallback={gmc.UsedFallbackResidual}\r\n" +
            $"threshold={extraction.ThresholdValue:F2}\r\n" +
            $"micro_threshold={microExtraction.ThresholdValue:F2}\r\n" +
            $"micro_motion_cue={microUsesMotionCue}\r\n" +
            $"micro_pool={microExtraction.AcceptedCandidateCount}\r\n" +
            $"micro_candidates={microExtraction.Measurements.Count}\r\n" +
            $"micro_rejected_contrast={microExtraction.RejectedByContrast}\r\n" +
            $"micro_rejected_structure={microExtraction.RejectedByStructure}\r\n" +
            $"micro_rejected_texture={microExtraction.RejectedByTexture}\r\n" +
            $"micro_rejected_duplicate={microExtraction.RejectedByDuplicate}\r\n" +
            $"rejected_shape={extraction.RejectedByShape}\r\n" +
            $"rejected_structure={extraction.RejectedByStructure}\r\n" +
            $"rejected_score={extraction.RejectedByScore}\r\n" +
            $"measurements={mergedMeasurements.Count}";

        _previousGray?.Dispose();
        _previousGray = currentSmallGray.Clone();

        return new DetectorScanResult(
            mergedMeasurements,
            new DetectorMetrics(
                gmc.MatchedFeatureCount,
                gmc.InlierCount,
                gmc.OutlierCount,
                extraction.ThresholdValue,
                mergedMeasurements.Count,
                microExtraction.Measurements.Count,
                extraction.RejectedByShape,
                extraction.RejectedByStructure,
                gmc.UsedFallbackResidual),
            new DetectorDebugArtifacts(
                currentSmallGray.Clone(),
                gmc.AlignedPrevious.Clone(),
                gmc.Residual.Clone(),
                whiteTopHat.Clone(),
                blackHat.Clone(),
                scoreMap.Clone(),
                extraction.BinaryMask.Clone(),
                extraction.EdgeMap.Clone(),
                extraction.CandidateOverlay.Clone(),
                microExtraction.ScoreMap.Clone(),
                microExtraction.CandidateOverlay.Clone(),
                gmc.SuppressionMask.Clone(),
                scoreSuppressionHeatmap.Clone(),
                summary));
    }

    public void Dispose()
    {
        _previousGray?.Dispose();
        _gmcEstimator.Dispose();
    }

    private static IReadOnlyList<Measurement> MergeMeasurements(
        IReadOnlyList<Measurement> coarseMeasurements,
        IReadOnlyList<Measurement> microMeasurements,
        int maxMeasurements)
    {
        var reservedMicroSlots = Math.Min(microMeasurements.Count, Math.Max(0, Math.Min(32, maxMeasurements / 2)));
        var coarseBudget = Math.Max(0, maxMeasurements - reservedMicroSlots);

        var coarseOrdered = coarseMeasurements
            .OrderByDescending(measurement => measurement.Score)
            .ThenByDescending(measurement => measurement.Area)
            .ToArray();
        var microOrdered = microMeasurements
            .OrderByDescending(measurement => measurement.Score)
            .ThenByDescending(measurement => measurement.Area)
            .ToArray();

        var merged = new List<Measurement>(maxMeasurements);

        AddMeasurements(merged, coarseOrdered.Take(coarseBudget));
        AddMeasurements(merged, microOrdered.Take(reservedMicroSlots));

        if (merged.Count < maxMeasurements)
        {
            AddMeasurements(merged, coarseOrdered.Skip(coarseBudget), maxMeasurements);
        }

        if (merged.Count < maxMeasurements)
        {
            AddMeasurements(merged, microOrdered.Skip(reservedMicroSlots), maxMeasurements);
        }

        return merged
            .OrderByDescending(measurement => measurement.Score)
            .ThenByDescending(measurement => measurement.Area)
            .Take(maxMeasurements)
            .ToArray();
    }

    private static void AddMeasurements(
        List<Measurement> merged,
        IEnumerable<Measurement> source,
        int maxMeasurements = int.MaxValue)
    {
        foreach (var measurement in source)
        {
            if (merged.Count >= maxMeasurements)
            {
                break;
            }

            var duplicateIndex = -1;
            for (var i = 0; i < merged.Count; i++)
            {
                var dx = merged[i].X - measurement.X;
                var dy = merged[i].Y - measurement.Y;
                if ((dx * dx) + (dy * dy) <= 100f)
                {
                    duplicateIndex = i;
                    break;
                }
            }

            if (duplicateIndex >= 0)
            {
                if (measurement.Score > merged[duplicateIndex].Score)
                {
                    merged[duplicateIndex] = measurement;
                }

                continue;
            }

            merged.Add(measurement);
        }
    }
}
