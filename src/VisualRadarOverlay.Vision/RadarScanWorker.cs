using VisualRadarOverlay.Capture;
using VisualRadarOverlay.Diagnostics;
using VisualRadarOverlay.Tracking;

namespace VisualRadarOverlay.Vision;

public sealed class RadarScanWorker
{
    private readonly LatestFrameSlot _latestFrameSlot;
    private readonly SmallTargetDetector _detector;
    private readonly FrameTimingMonitor _timingMonitor;
    private readonly PerfCounters _perfCounters;
    private readonly DebugFrameDumper? _debugFrameDumper;
    private readonly TimeSpan _scanInterval;
    private readonly int _debugImageDumpStride;
    private long _lastProcessedVersion;
    private long _processedScanCount;

    public RadarScanWorker(
        LatestFrameSlot latestFrameSlot,
        SmallTargetDetector detector,
        FrameTimingMonitor timingMonitor,
        PerfCounters perfCounters,
        DebugFrameDumper? debugFrameDumper,
        double scanHz,
        int debugImageDumpStride = 1)
    {
        if (scanHz <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(scanHz));
        }

        _latestFrameSlot = latestFrameSlot;
        _detector = detector;
        _timingMonitor = timingMonitor;
        _perfCounters = perfCounters;
        _debugFrameDumper = debugFrameDumper;
        _scanInterval = TimeSpan.FromSeconds(1d / scanHz);
        _debugImageDumpStride = Math.Max(1, debugImageDumpStride);
    }

    public event EventHandler<MeasurementsProducedEventArgs>? MeasurementsProduced;

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(_scanInterval);
        while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!_latestFrameSlot.TryGetIfNewer(_lastProcessedVersion, out var frame))
            {
                continue;
            }

            using var scanResult = _timingMonitor.Measure("vision.scan_ms", () => _detector.Scan(frame));
            _lastProcessedVersion = frame.Version;
            _processedScanCount++;

            _perfCounters.Set("vision.matches", scanResult.Metrics.MatchedFeatures);
            _perfCounters.Set("vision.inliers", scanResult.Metrics.InlierCount);
            _perfCounters.Set("vision.outliers", scanResult.Metrics.OutlierCount);
            _perfCounters.Set("vision.measurements", scanResult.Metrics.MeasurementCount);
            _perfCounters.Set("vision.micro", scanResult.Metrics.MicroCandidateCount);
            _perfCounters.Set("vision.threshold", scanResult.Metrics.ThresholdValue);
            _perfCounters.Set("vision.reject_shape", scanResult.Metrics.RejectedByShapeCount);
            _perfCounters.Set("vision.reject_structure", scanResult.Metrics.RejectedByStructureCount);
            _perfCounters.Set("vision.fallback", scanResult.Metrics.UsedFallbackResidual ? 1d : 0d);

            if (_debugFrameDumper is not null)
            {
                await DumpArtifactsAsync(
                        frame,
                        scanResult.DebugArtifacts,
                        shouldDumpImages: _processedScanCount % _debugImageDumpStride == 0,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            MeasurementsProduced?.Invoke(this, new MeasurementsProducedEventArgs(scanResult.Measurements, frame.Version, frame.CapturedAt.ToUnixTimeMilliseconds()));
        }
    }

    private async Task DumpArtifactsAsync(
        CaptureFrame frame,
        DetectorDebugArtifacts debugArtifacts,
        bool shouldDumpImages,
        CancellationToken cancellationToken)
    {
        var stem = $"scan_{frame.Version:D6}";
        var summary =
            $"frame={frame.Version}\r\n" +
            $"timestamp={frame.CapturedAt:O}\r\n" +
            $"image_dump={(shouldDumpImages ? "full" : "summary-only")}\r\n" +
            $"{debugArtifacts.Summary}";

        await _debugFrameDumper!
            .DumpTextAsync("scan", stem, summary, cancellationToken)
            .ConfigureAwait(false);

        if (!shouldDumpImages)
        {
            return;
        }

        await DumpMatAsync("gray", stem, debugArtifacts.Gray, cancellationToken).ConfigureAwait(false);
        await DumpMatAsync("aligned_previous", stem, debugArtifacts.AlignedPrevious, cancellationToken).ConfigureAwait(false);
        await DumpMatAsync("residual", stem, debugArtifacts.Residual, cancellationToken).ConfigureAwait(false);
        await DumpMatAsync("tophat", stem, debugArtifacts.WhiteTopHat, cancellationToken).ConfigureAwait(false);
        await DumpMatAsync("blackhat", stem, debugArtifacts.BlackHat, cancellationToken).ConfigureAwait(false);
        await DumpMatAsync("score", stem, debugArtifacts.ScoreMap, cancellationToken).ConfigureAwait(false);
        await DumpMatAsync("binary", stem, debugArtifacts.BinaryMask, cancellationToken).ConfigureAwait(false);
        await DumpMatAsync("edge", stem, debugArtifacts.EdgeMap, cancellationToken).ConfigureAwait(false);
        await DumpMatAsync("candidate_overlay", stem, debugArtifacts.CandidateOverlay, cancellationToken).ConfigureAwait(false);
        await DumpMatAsync("micro_score", stem, debugArtifacts.MicroScoreMap, cancellationToken).ConfigureAwait(false);
        await DumpMatAsync("micro_candidates", stem, debugArtifacts.MicroCandidateOverlay, cancellationToken).ConfigureAwait(false);
        await DumpMatAsync("gmc_suppression", stem, debugArtifacts.GmcSuppressionMask, cancellationToken).ConfigureAwait(false);
        await DumpMatAsync("score_suppression", stem, debugArtifacts.ScoreSuppressionHeatmap, cancellationToken).ConfigureAwait(false);
    }

    private async Task DumpMatAsync(string category, string stem, OpenCvSharp.Mat mat, CancellationToken cancellationToken)
    {
        OpenCvSharp.Mat normalized;

        if (mat.Type() == OpenCvSharp.MatType.CV_8UC1)
        {
            normalized = mat.Clone();
        }
        else
        {
            normalized = new OpenCvSharp.Mat();
            OpenCvSharp.Cv2.Normalize(mat, normalized, 0, 255, OpenCvSharp.NormTypes.MinMax, (int)OpenCvSharp.MatType.CV_8UC1);
        }

        using (normalized)
        {
            normalized.GetArray(out byte[] pixels);
            await _debugFrameDumper!
                .DumpPgmAsync(category, stem, normalized.Cols, normalized.Rows, pixels, cancellationToken)
                .ConfigureAwait(false);
        }
    }
}

public sealed class MeasurementsProducedEventArgs : EventArgs
{
    public MeasurementsProducedEventArgs(IReadOnlyList<Measurement> measurements, long sourceFrameVersion, long timestamp)
    {
        Measurements = measurements;
        SourceFrameVersion = sourceFrameVersion;
        Timestamp = timestamp;
    }

    public IReadOnlyList<Measurement> Measurements { get; }

    public long SourceFrameVersion { get; }

    public long Timestamp { get; }
}
