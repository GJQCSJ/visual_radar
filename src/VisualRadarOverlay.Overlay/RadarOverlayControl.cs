using System.Windows;
using System.Windows.Media;
using VisualRadarOverlay.Tracking;

namespace VisualRadarOverlay.Overlay;

public sealed class RadarOverlayControl : FrameworkElement
{
    private IReadOnlyList<TrackSnapshot> _snapshots = Array.Empty<TrackSnapshot>();
    private int _sourceWidth;
    private int _sourceHeight;
    private string _statusText = "initializing";

    public void UpdateScene(IReadOnlyList<TrackSnapshot> snapshots, int sourceWidth, int sourceHeight)
    {
        _snapshots = snapshots;
        _sourceWidth = sourceWidth;
        _sourceHeight = sourceHeight;
        InvalidateVisual();
    }

    public void UpdateStatus(string statusText)
    {
        _statusText = statusText;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        OverlayRenderer.DrawScene(drawingContext, RenderSize, _snapshots, _statusText, _sourceWidth, _sourceHeight);
    }
}
