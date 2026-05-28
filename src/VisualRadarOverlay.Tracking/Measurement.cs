namespace VisualRadarOverlay.Tracking;

public readonly record struct Measurement(
    float X,
    float Y,
    float Score,
    float Area,
    float Width,
    float Height,
    long Timestamp);
