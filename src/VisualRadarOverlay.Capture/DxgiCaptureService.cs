using System.Threading;
using VisualRadarOverlay.Diagnostics;

namespace VisualRadarOverlay.Capture;

public sealed class DxgiCaptureService : IDisposable
{
    private readonly LatestFrameSlot _latestFrameSlot;
    private readonly FrameTimingMonitor _timingMonitor;
    private readonly CaptureServiceOptions _options;
    private readonly object _sync = new();

    private IFrameCaptureBackend? _backend;
    private FrameBufferPool? _bufferPool;
    private CaptureStatusSnapshot _status = CaptureStatusSnapshot.Uninitialized;

    public DxgiCaptureService(
        LatestFrameSlot latestFrameSlot,
        FrameTimingMonitor timingMonitor,
        CaptureServiceOptions options)
    {
        if (options.TargetFramesPerSecond <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }

        _latestFrameSlot = latestFrameSlot;
        _timingMonitor = timingMonitor;
        _options = options;
    }

    public CaptureStatusSnapshot GetStatusSnapshot()
    {
        lock (_sync)
        {
            return _status;
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _backend?.Dispose();
            _backend = null;
            _bufferPool = null;
        }
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        EnsureBackend(forceSyntheticFallback: false);

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1d / _options.TargetFramesPerSecond));
        while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
        {
            var backend = GetBackend();
            var bufferPool = GetBufferPool();
            var frame = bufferPool.RentNext(DateTimeOffset.UtcNow);

            try
            {
                var hasFrame = _timingMonitor.Measure("capture.capture_ms", () => backend.TryCapture(frame, _options.AcquireTimeoutMilliseconds));
                if (!hasFrame)
                {
                    continue;
                }

                _latestFrameSlot.Publish(frame);
                UpdateStatus(backend, "running");
            }
            catch (CaptureBackendLostException exception)
            {
                UpdateStatus(backend, exception.Message);
                EnsureBackend(forceSyntheticFallback: false);
            }
            catch (CaptureBackendException exception)
            {
                UpdateStatus(backend, exception.Message);
                EnsureBackend(forceSyntheticFallback: true);
            }
        }
    }

    private IFrameCaptureBackend GetBackend()
    {
        lock (_sync)
        {
            return _backend ?? throw new InvalidOperationException("Capture backend is not initialized.");
        }
    }

    private FrameBufferPool GetBufferPool()
    {
        lock (_sync)
        {
            return _bufferPool ?? throw new InvalidOperationException("Frame buffer pool is not initialized.");
        }
    }

    private void EnsureBackend(bool forceSyntheticFallback)
    {
        lock (_sync)
        {
            _backend?.Dispose();
            _backend = forceSyntheticFallback
                ? CreateSyntheticFallback(GetForcedFallbackReason())
                : CreateConfiguredBackend();
            _bufferPool = new FrameBufferPool(_backend.Width, _backend.Height);
            _status = new CaptureStatusSnapshot(
                _backend.BackendName,
                _backend.IsFallback,
                true,
                _backend.Width,
                _backend.Height,
                _backend.Description);
        }
    }

    private IFrameCaptureBackend CreateConfiguredBackend()
    {
        return _options.InputKind switch
        {
            CaptureInputKind.VideoFile => CreateVideoOrFallbackBackend(),
            _ => CreateBestAvailableDesktopBackend(),
        };
    }

    private IFrameCaptureBackend CreateBestAvailableDesktopBackend()
    {
        try
        {
            return DesktopDuplicationCaptureBackend.CreatePrimaryOutput();
        }
        catch (Exception exception)
        {
            return CreateSyntheticFallback($"DXGI unavailable: {exception.Message}");
        }
    }

    private IFrameCaptureBackend CreateVideoOrFallbackBackend()
    {
        if (string.IsNullOrWhiteSpace(_options.VideoFilePath))
        {
            return CreateSyntheticFallback("Video-file capture selected without a file path.");
        }

        try
        {
            return VideoFileCaptureBackend.Create(_options.VideoFilePath, _options.LoopVideoPlayback);
        }
        catch (Exception exception)
        {
            return CreateSyntheticFallback($"Video input unavailable: {exception.Message}");
        }
    }

    private SyntheticCaptureBackend CreateSyntheticFallback(string reason)
    {
        _status = new CaptureStatusSnapshot(
            "synthetic",
            true,
            true,
            _options.FallbackWidth,
            _options.FallbackHeight,
            reason);

        return new SyntheticCaptureBackend(_options.FallbackWidth, _options.FallbackHeight);
    }

    private string GetForcedFallbackReason()
    {
        return _options.InputKind switch
        {
            CaptureInputKind.VideoFile => "Video capture failed, using fallback scene",
            _ => "DXGI capture failed, using fallback scene",
        };
    }

    private void UpdateStatus(IFrameCaptureBackend backend, string message)
    {
        lock (_sync)
        {
            _status = new CaptureStatusSnapshot(
                backend.BackendName,
                backend.IsFallback,
                true,
                backend.Width,
                backend.Height,
                message);
        }
    }
}
