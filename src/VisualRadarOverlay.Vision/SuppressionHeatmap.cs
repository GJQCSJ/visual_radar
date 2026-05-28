using OpenCvSharp;

namespace VisualRadarOverlay.Vision;

public sealed class SuppressionHeatmap
{
    private float[] _values = [];
    private int _width;
    private int _height;

    public void UpdateFromMask(Mat suppressionMask)
    {
        EnsureSize(suppressionMask.Cols, suppressionMask.Rows);

        for (var y = 0; y < _height; y++)
        {
            var rowStart = y * _width;

            for (var x = 0; x < _width; x++)
            {
                var sourceValue = suppressionMask.At<byte>(y, x) / 255f;
                _values[rowStart + x] = Math.Clamp((_values[rowStart + x] * 0.78f) + (sourceValue * 0.35f), 0f, 1f);
            }
        }
    }

    public void ApplyTo(Mat scoreMap)
    {
        EnsureSize(scoreMap.Cols, scoreMap.Rows);

        for (var y = 0; y < _height; y++)
        {
            var rowStart = y * _width;

            for (var x = 0; x < _width; x++)
            {
                var penalty = (byte)Math.Clamp((int)MathF.Round(_values[rowStart + x] * 96f), 0, 96);
                var source = scoreMap.At<byte>(y, x);
                scoreMap.Set(y, x, (byte)Math.Max(0, source - penalty));
            }
        }
    }

    public Mat CreateDebugHeatmap()
    {
        var heatmap = new Mat(new Size(_width, _height), MatType.CV_8UC1, Scalar.Black);

        for (var y = 0; y < _height; y++)
        {
            var rowStart = y * _width;
            for (var x = 0; x < _width; x++)
            {
                heatmap.Set(y, x, (byte)Math.Clamp((int)MathF.Round(_values[rowStart + x] * 255f), 0, 255));
            }
        }

        return heatmap;
    }

    private void EnsureSize(int width, int height)
    {
        if (_width == width && _height == height && _values.Length == width * height)
        {
            return;
        }

        _width = width;
        _height = height;
        _values = new float[width * height];
    }
}
