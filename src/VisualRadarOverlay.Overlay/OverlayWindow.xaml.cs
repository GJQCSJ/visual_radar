using System.Windows;
using VisualRadarOverlay.Tracking;

namespace VisualRadarOverlay.Overlay;

public partial class OverlayWindow : Window
{
    public OverlayWindow()
    {
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;
    }

    public void UpdateScene(IReadOnlyList<TrackSnapshot> snapshots, int sourceWidth, int sourceHeight)
    {
        OverlaySurface.UpdateScene(snapshots, sourceWidth, sourceHeight);
    }

    public void UpdateStatus(string statusText)
    {
        OverlaySurface.UpdateStatus(statusText);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        WindowCaptureInterop.ApplyOverlayStyles(this);
        WindowState = WindowState.Maximized;
    }
}
