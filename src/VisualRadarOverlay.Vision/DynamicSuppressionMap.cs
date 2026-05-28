using OpenCvSharp;

namespace VisualRadarOverlay.Vision;

public sealed class DynamicSuppressionMap
{
    private float[] _values = [];
    private int _width;
    private int _height;

    public void Update(Size size, IReadOnlyList<Point2f> outliers, IReadOnlyList<Point2f> inliers)
    {
        EnsureSize(size);
        Decay(0.84f);
        StampPoints(outliers, radius: Math.Max(6, Math.Min(size.Width, size.Height) / 32), delta: 0.22f);
        StampPoints(inliers, radius: Math.Max(4, Math.Min(size.Width, size.Height) / 40), delta: -0.08f);
        ClampValues();
    }

    public Mat CreateBinaryMask(Size size, float threshold = 0.55f)
    {
        EnsureSize(size);
        var mask = new Mat(size, MatType.CV_8UC1, Scalar.Black);

        for (var y = 0; y < _height; y++)
        {
            for (var x = 0; x < _width; x++)
            {
                if (_values[(y * _width) + x] >= threshold)
                {
                    mask.Set(y, x, byte.MaxValue);
                }
            }
        }

        return mask;
    }

    public Mat CreatePointMask(Size size, IReadOnlyList<Point2f> points, int radius)
    {
        EnsureSize(size);
        var mask = new Mat(size, MatType.CV_8UC1, Scalar.Black);

        foreach (var point in points)
        {
            Cv2.Circle(mask, (Point)point, radius, Scalar.White, -1, LineTypes.Link8);
        }

        return mask;
    }

    public float GetPenalty(float x, float y, Size size)
    {
        EnsureSize(size);
        var px = Math.Clamp((int)MathF.Round(x), 0, _width - 1);
        var py = Math.Clamp((int)MathF.Round(y), 0, _height - 1);
        return _values[(py * _width) + px];
    }

    public Mat CreateHeatmap(Size size)
    {
        EnsureSize(size);
        var heatmap = new Mat(size, MatType.CV_8UC1, Scalar.Black);

        for (var y = 0; y < _height; y++)
        {
            for (var x = 0; x < _width; x++)
            {
                heatmap.Set(y, x, (byte)Math.Clamp((int)MathF.Round(_values[(y * _width) + x] * 255f), 0, 255));
            }
        }

        return heatmap;
    }

    private void EnsureSize(Size size)
    {
        if (_width == size.Width && _height == size.Height && _values.Length == _width * _height)
        {
            return;
        }

        _width = size.Width;
        _height = size.Height;
        _values = new float[_width * _height];
    }

    private void Decay(float factor)
    {
        for (var i = 0; i < _values.Length; i++)
        {
            _values[i] *= factor;
        }
    }

    private void StampPoints(IReadOnlyList<Point2f> points, int radius, float delta)
    {
        if (points.Count == 0)
        {
            return;
        }

        var radiusSquared = radius * radius;

        foreach (var point in points)
        {
            var centerX = Math.Clamp((int)MathF.Round(point.X), 0, _width - 1);
            var centerY = Math.Clamp((int)MathF.Round(point.Y), 0, _height - 1);
            var left = Math.Max(0, centerX - radius);
            var right = Math.Min(_width - 1, centerX + radius);
            var top = Math.Max(0, centerY - radius);
            var bottom = Math.Min(_height - 1, centerY + radius);

            for (var y = top; y <= bottom; y++)
            {
                var dy = y - centerY;
                var rowStart = y * _width;

                for (var x = left; x <= right; x++)
                {
                    var dx = x - centerX;
                    var distanceSquared = (dx * dx) + (dy * dy);
                    if (distanceSquared > radiusSquared)
                    {
                        continue;
                    }

                    var weight = 1f - (distanceSquared / (float)radiusSquared);
                    _values[rowStart + x] += delta * weight;
                }
            }
        }
    }

    private void ClampValues()
    {
        for (var i = 0; i < _values.Length; i++)
        {
            _values[i] = Math.Clamp(_values[i], 0f, 1f);
        }
    }
}
