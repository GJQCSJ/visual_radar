using OpenCvSharp;

namespace VisualRadarOverlay.Vision;

public sealed class MorphologyFusion
{
    public Mat Combine(Mat residual, Mat whiteTopHat, Mat blackHat)
    {
        using var residual8 = NormalizeTo8U(residual);
        using var white8 = NormalizeTo8U(whiteTopHat);
        using var black8 = NormalizeTo8U(blackHat);
        using var whiteBlack = new Mat();
        using var fused = new Mat();

        Cv2.AddWeighted(white8, 0.35, black8, 0.65, 0, whiteBlack);
        Cv2.AddWeighted(residual8, 0.35, whiteBlack, 0.65, 0, fused);
        return fused.Clone();
    }

    private static Mat NormalizeTo8U(Mat source)
    {
        var destination = new Mat();
        Cv2.Normalize(source, destination, 0, 255, NormTypes.MinMax, (int)MatType.CV_8UC1);
        return destination;
    }
}
