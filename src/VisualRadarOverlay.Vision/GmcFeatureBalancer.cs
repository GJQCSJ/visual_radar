using OpenCvSharp;

namespace VisualRadarOverlay.Vision;

public sealed class GmcFeatureBalancer
{
    private readonly int _gridColumns;
    private readonly int _gridRows;
    private readonly int _maxPerCell;
    private readonly int _borderMargin;

    public GmcFeatureBalancer(int gridColumns = 6, int gridRows = 4, int maxPerCell = 12, int borderMargin = 4)
    {
        _gridColumns = gridColumns;
        _gridRows = gridRows;
        _maxPerCell = maxPerCell;
        _borderMargin = borderMargin;
    }

    public Point2f[] Select(Point2f[] candidates, Size size, Mat? exclusionMask)
    {
        if (candidates.Length == 0)
        {
            return [];
        }

        var cellCounts = new int[_gridColumns * _gridRows];
        var accepted = new List<Point2f>(Math.Min(candidates.Length, _gridColumns * _gridRows * _maxPerCell));

        foreach (var candidate in candidates)
        {
            var x = (int)MathF.Round(candidate.X);
            var y = (int)MathF.Round(candidate.Y);

            if (x < _borderMargin || y < _borderMargin || x >= size.Width - _borderMargin || y >= size.Height - _borderMargin)
            {
                continue;
            }

            if (exclusionMask is not null && !exclusionMask.Empty() && exclusionMask.At<byte>(y, x) > 0)
            {
                continue;
            }

            var cellX = Math.Clamp((x * _gridColumns) / size.Width, 0, _gridColumns - 1);
            var cellY = Math.Clamp((y * _gridRows) / size.Height, 0, _gridRows - 1);
            var cellIndex = (cellY * _gridColumns) + cellX;

            if (cellCounts[cellIndex] >= _maxPerCell)
            {
                continue;
            }

            cellCounts[cellIndex]++;
            accepted.Add(candidate);
        }

        return accepted.ToArray();
    }
}
