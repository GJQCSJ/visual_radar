using System.IO;
using System.Windows;
using VisualRadarOverlay.Capture;

namespace VisualRadarOverlay.App;

public sealed record AppConfig(
    double CaptureFps,
    int CaptureAcquireTimeoutMilliseconds,
    int FallbackFrameWidth,
    int FallbackFrameHeight,
    double ScanHz,
    double OverlayFps,
    double TelemetryIntervalSeconds,
    int DebugImageDumpStride,
    float MinTrackSeedScore,
    int MaxNewTracksPerScan,
    string DebugOutputDirectory,
    CaptureInputKind CaptureInputKind,
    string? VideoFilePath,
    bool LoopVideoPlayback,
    bool ShowTentativeTracks,
    bool ShowLostTracks,
    int MaxVisibleTracks)
{
    public static AppConfig CreateDefault()
    {
        var fallbackFrameWidth = Math.Max(1280, (int)Math.Ceiling(SystemParameters.PrimaryScreenWidth));
        var fallbackFrameHeight = Math.Max(720, (int)Math.Ceiling(SystemParameters.PrimaryScreenHeight));
        var debugOutputDirectory = Path.Combine(AppContext.BaseDirectory, "artifacts", "debug");

        return new AppConfig(
            CaptureFps: 30,
            CaptureAcquireTimeoutMilliseconds: 10,
            FallbackFrameWidth: fallbackFrameWidth,
            FallbackFrameHeight: fallbackFrameHeight,
            ScanHz: 5,
            OverlayFps: 60,
            TelemetryIntervalSeconds: 1,
            DebugImageDumpStride: 4,
            MinTrackSeedScore: 0.36f,
            MaxNewTracksPerScan: 12,
            DebugOutputDirectory: debugOutputDirectory,
            CaptureInputKind: CaptureInputKind.Desktop,
            VideoFilePath: null,
            LoopVideoPlayback: true,
            ShowTentativeTracks: false,
            ShowLostTracks: false,
            MaxVisibleTracks: 24);
    }
}
