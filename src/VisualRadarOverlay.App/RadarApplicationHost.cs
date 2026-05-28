using System.Windows.Threading;
using VisualRadarOverlay.Capture;
using VisualRadarOverlay.Diagnostics;
using VisualRadarOverlay.Overlay;
using VisualRadarOverlay.Tracking;
using VisualRadarOverlay.Vision;

namespace VisualRadarOverlay.App;

public sealed class RadarApplicationHost : IAsyncDisposable
{
    private readonly CancellationTokenSource _shutdown = new();
    private readonly PerfCounters _perfCounters;
    private readonly LatestFrameSlot _latestFrameSlot;
    private readonly DxgiCaptureService _captureService;
    private readonly TrackerManager _trackerManager;
    private readonly SmallTargetDetector _smallTargetDetector;
    private readonly RadarScanWorker _radarScanWorker;
    private readonly RuntimeTelemetryWriter _runtimeTelemetryWriter;
    private readonly DispatcherTimer _overlayTimer;
    private readonly List<Task> _backgroundTasks = new();
    private int _lastRenderedTrackCount;

    public RadarApplicationHost(AppConfig config)
    {
        Config = config;
        _perfCounters = new PerfCounters();
        var timingMonitor = new FrameTimingMonitor(_perfCounters);
        var debugFrameDumper = new DebugFrameDumper(config.DebugOutputDirectory);

        _latestFrameSlot = new LatestFrameSlot();
        _captureService = new DxgiCaptureService(
            _latestFrameSlot,
            timingMonitor,
            new CaptureServiceOptions(
                config.CaptureFps,
                config.CaptureAcquireTimeoutMilliseconds,
                config.FallbackFrameWidth,
                config.FallbackFrameHeight,
                config.CaptureInputKind,
                config.VideoFilePath,
                config.LoopVideoPlayback));
        _trackerManager = new TrackerManager(
            confirmationHitsRequired: 2,
            minTrackSeedScore: config.MinTrackSeedScore,
            maxBirthsPerScan: config.MaxNewTracksPerScan);
        _smallTargetDetector = new SmallTargetDetector(
            new GmcEstimator(),
            new MorphologyFusion(),
            new CandidateFilter(),
            new MicroTargetLocalizer(),
            new SuppressionHeatmap());
        _radarScanWorker = new RadarScanWorker(
            _latestFrameSlot,
            _smallTargetDetector,
            timingMonitor,
            _perfCounters,
            debugFrameDumper,
            config.ScanHz,
            config.DebugImageDumpStride);
        _radarScanWorker.MeasurementsProduced += OnMeasurementsProduced;
        _runtimeTelemetryWriter = new RuntimeTelemetryWriter(debugFrameDumper, _perfCounters, BuildStatusText);

        OverlayWindow = new OverlayWindow();
        OverlayWindow.UpdateStatus(BuildStatusText());

        _overlayTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromSeconds(1d / config.OverlayFps),
        };

        _overlayTimer.Tick += (_, _) => RenderOverlayFrame();
    }

    public AppConfig Config { get; }

    public OverlayWindow OverlayWindow { get; }

    public string GetStatusText()
    {
        return BuildStatusText();
    }

    public void Start()
    {
        OverlayWindow.Show();
        _overlayTimer.Start();
        _backgroundTasks.Add(_captureService.RunAsync(_shutdown.Token));
        _backgroundTasks.Add(_radarScanWorker.RunAsync(_shutdown.Token));
        _backgroundTasks.Add(_runtimeTelemetryWriter.RunAsync(TimeSpan.FromSeconds(Config.TelemetryIntervalSeconds), _shutdown.Token));
    }

    public async ValueTask DisposeAsync()
    {
        _overlayTimer.Stop();
        _shutdown.Cancel();

        try
        {
            await Task.WhenAll(_backgroundTasks).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _radarScanWorker.MeasurementsProduced -= OnMeasurementsProduced;
            _smallTargetDetector.Dispose();
            _captureService.Dispose();
            _shutdown.Dispose();
        }

        await OverlayWindow.Dispatcher.InvokeAsync(() =>
        {
            if (OverlayWindow.IsVisible)
            {
                OverlayWindow.Close();
            }
        });
    }

    private void OnMeasurementsProduced(object? sender, MeasurementsProducedEventArgs e)
    {
        _trackerManager.ApplyMeasurements(e.Measurements, e.Timestamp);
    }

    private void RenderOverlayFrame()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var captureStatus = _captureService.GetStatusSnapshot();
        _trackerManager.PredictTo(now);
        var visibleSnapshots = SelectVisibleSnapshots(_trackerManager.GetSnapshots(now));
        _lastRenderedTrackCount = visibleSnapshots.Count;
        OverlayWindow.UpdateScene(visibleSnapshots, captureStatus.Width, captureStatus.Height);
        OverlayWindow.UpdateStatus(BuildStatusText());
    }

    private string BuildStatusText()
    {
        var captureStatus = _captureService.GetStatusSnapshot();
        var captureMilliseconds = _perfCounters.Get("capture.capture_ms");
        var scanMilliseconds = _perfCounters.Get("vision.scan_ms");
        var matchedFeatures = _perfCounters.Get("vision.matches");
        var inliers = _perfCounters.Get("vision.inliers");
        var outliers = _perfCounters.Get("vision.outliers");
        var detections = _perfCounters.Get("vision.measurements");
        var microDetections = _perfCounters.Get("vision.micro");
        var threshold = _perfCounters.Get("vision.threshold");
        var rejectedShape = _perfCounters.Get("vision.reject_shape");
        var rejectedStructure = _perfCounters.Get("vision.reject_structure");
        var fallbackResidual = _perfCounters.Get("vision.fallback") > 0.5d ? "fallback" : "affine";
        var backendQualifier = captureStatus.IsFallback ? "fallback" : "live";

        return
            $"capture={captureStatus.BackendName} {backendQualifier} {captureStatus.Width}x{captureStatus.Height}\n" +
            $"latest={_latestFrameSlot.LatestVersion}  tracks={_lastRenderedTrackCount}/{_trackerManager.LiveTrackCount}  cap={captureMilliseconds:F1}ms  scan={scanMilliseconds:F1}ms\n" +
            $"gmc={fallbackResidual}  matches={matchedFeatures:F0}  inliers={inliers:F0}  outliers={outliers:F0}  det={detections:F0}  micro={microDetections:F0}  thr={threshold:F1}\n" +
            $"rej_shape={rejectedShape:F0}  rej_struct={rejectedStructure:F0}  dump_stride={Config.DebugImageDumpStride}\n" +
            $"{captureStatus.Message}";
    }

    private IReadOnlyList<TrackSnapshot> SelectVisibleSnapshots(IReadOnlyList<TrackSnapshot> snapshots)
    {
        IEnumerable<TrackSnapshot> query = snapshots;

        query = query.Where(snapshot => snapshot.State switch
        {
            TrackState.Confirmed => true,
            TrackState.Tentative => Config.ShowTentativeTracks,
            TrackState.Lost => Config.ShowLostTracks,
            _ => false,
        });

        query = query
            .OrderByDescending(snapshot => snapshot.State == TrackState.Confirmed)
            .ThenBy(snapshot => snapshot.MissCount)
            .ThenByDescending(snapshot => snapshot.Confidence)
            .ThenByDescending(snapshot => snapshot.HitCount)
            .ThenBy(snapshot => snapshot.TrackId);

        if (Config.MaxVisibleTracks > 0)
        {
            query = query.Take(Config.MaxVisibleTracks);
        }

        return query.ToArray();
    }
}
