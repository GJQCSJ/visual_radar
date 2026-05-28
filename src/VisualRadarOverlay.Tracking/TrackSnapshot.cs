namespace VisualRadarOverlay.Tracking;

public readonly record struct TrackSnapshot(
    int TrackId,
    float X,
    float Y,
    float VelocityX,
    float VelocityY,
    float Confidence,
    TrackState State,
    int HitCount,
    int MissCount,
    long Timestamp);
