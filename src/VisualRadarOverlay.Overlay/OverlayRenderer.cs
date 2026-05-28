using System.Globalization;
using System.Windows;
using System.Windows.Media;
using VisualRadarOverlay.Tracking;

namespace VisualRadarOverlay.Overlay;

public static class OverlayRenderer
{
    private static readonly Typeface Typeface = new(new FontFamily("Consolas"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Pen TentativePen = CreatePen(Color.FromRgb(240, 210, 60));
    private static readonly Pen ConfirmedPen = CreatePen(Color.FromRgb(255, 80, 80));
    private static readonly Pen LostPen = CreatePen(Color.FromRgb(160, 160, 160));
    private static readonly Pen DebugReticlePen = CreatePen(Color.FromRgb(70, 220, 220));
    private static readonly Brush StatusBrush = Brushes.LawnGreen;

    public static void DrawScene(DrawingContext dc, Size renderSize, IReadOnlyList<TrackSnapshot> snapshots, string statusText, int sourceWidth, int sourceHeight)
    {
        DrawCenterReticle(dc, renderSize);

        foreach (var snapshot in snapshots)
        {
            DrawTrack(dc, snapshot, renderSize, sourceWidth, sourceHeight);
        }

        DrawStatus(dc, renderSize, statusText);
    }

    private static void DrawTrack(DrawingContext dc, TrackSnapshot snapshot, Size renderSize, int sourceWidth, int sourceHeight)
    {
        var pen = snapshot.State switch
        {
            TrackState.Confirmed => ConfirmedPen,
            TrackState.Lost => LostPen,
            _ => TentativePen,
        };

        var scaleX = sourceWidth > 0 ? renderSize.Width / sourceWidth : 1d;
        var scaleY = sourceHeight > 0 ? renderSize.Height / sourceHeight : 1d;

        const double boxHalfSize = 18d;
        var center = new Point(snapshot.X * scaleX, snapshot.Y * scaleY);
        var box = new Rect(center.X - boxHalfSize, center.Y - boxHalfSize, boxHalfSize * 2, boxHalfSize * 2);
        dc.DrawRectangle(null, pen, box);
        dc.DrawLine(pen, new Point(center.X - 6, center.Y), new Point(center.X + 6, center.Y));
        dc.DrawLine(pen, new Point(center.X, center.Y - 6), new Point(center.X, center.Y + 6));
        dc.DrawEllipse(null, pen, center, 6, 6);

        var velocityEnd = new Point(center.X + (snapshot.VelocityX * 0.5 * scaleX), center.Y + (snapshot.VelocityY * 0.5 * scaleY));
        dc.DrawLine(pen, center, velocityEnd);

        var label = new FormattedText(
            $"T{snapshot.TrackId} {snapshot.State}",
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            Typeface,
            12,
            pen.Brush,
            1.0);

        dc.DrawText(label, new Point(box.Left, box.Top - 16));
    }

    private static void DrawCenterReticle(DrawingContext dc, Size renderSize)
    {
        var center = new Point(renderSize.Width / 2d, renderSize.Height / 2d);
        dc.DrawEllipse(null, DebugReticlePen, center, 22, 22);
        dc.DrawLine(DebugReticlePen, new Point(center.X - 28, center.Y), new Point(center.X + 28, center.Y));
        dc.DrawLine(DebugReticlePen, new Point(center.X, center.Y - 28), new Point(center.X, center.Y + 28));
    }

    private static void DrawStatus(DrawingContext dc, Size renderSize, string statusText)
    {
        var status = new FormattedText(
            statusText,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            Typeface,
            14,
            StatusBrush,
            1.0);

        dc.DrawText(status, new Point(24, Math.Max(16, renderSize.Height - 36)));
    }

    private static Pen CreatePen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();

        var pen = new Pen(brush, 1.5);
        pen.Freeze();
        return pen;
    }
}
