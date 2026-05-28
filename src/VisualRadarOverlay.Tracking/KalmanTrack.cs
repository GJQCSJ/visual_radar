namespace VisualRadarOverlay.Tracking;

public sealed class KalmanTrack
{
    private readonly Queue<bool> _recentScanResults = new();
    private readonly int _confirmationHitsRequired;
    private readonly int _historyWindow;
    private readonly int _lostAfterMisses;
    private readonly int _deleteAfterMisses;

    private float _x;
    private float _y;
    private float _vx;
    private float _vy;
    private float _confidence;
    private long _lastTimestamp;

    public KalmanTrack(
        int trackId,
        in Measurement seed,
        int confirmationHitsRequired,
        int historyWindow,
        int lostAfterMisses,
        int deleteAfterMisses)
    {
        TrackId = trackId;
        _x = seed.X;
        _y = seed.Y;
        _confidence = seed.Score;
        _lastTimestamp = seed.Timestamp;
        _confirmationHitsRequired = confirmationHitsRequired;
        _historyWindow = historyWindow;
        _lostAfterMisses = lostAfterMisses;
        _deleteAfterMisses = deleteAfterMisses;
        RecordScanResult(true);
        HitCount = 1;
        State = TrackState.Tentative;
    }

    public int TrackId { get; }

    public int HitCount { get; private set; }

    public int MissCount { get; private set; }

    public TrackState State { get; private set; }

    public void PredictTo(long timestamp)
    {
        if (timestamp <= _lastTimestamp)
        {
            return;
        }

        var dtSeconds = (timestamp - _lastTimestamp) / 1000f;
        _x += _vx * dtSeconds;
        _y += _vy * dtSeconds;
        _lastTimestamp = timestamp;
    }

    public (float X, float Y) GetPredictedPoint(long timestamp)
    {
        if (timestamp <= _lastTimestamp)
        {
            return (_x, _y);
        }

        var dtSeconds = (timestamp - _lastTimestamp) / 1000f;
        return (_x + (_vx * dtSeconds), _y + (_vy * dtSeconds));
    }

    public void Correct(in Measurement measurement)
    {
        PredictTo(measurement.Timestamp);

        var residualX = measurement.X - _x;
        var residualY = measurement.Y - _y;

        const float alpha = 0.60f;
        const float beta = 0.18f;

        _x += alpha * residualX;
        _y += alpha * residualY;
        _vx += beta * residualX;
        _vy += beta * residualY;

        HitCount++;
        MissCount = 0;
        _confidence = Math.Clamp((_confidence * 0.65f) + (measurement.Score * 0.35f), 0f, 1f);

        RecordScanResult(true);

        if (State == TrackState.Lost)
        {
            State = TrackState.Confirmed;
            return;
        }

        if (State == TrackState.Tentative && _recentScanResults.Count(result => result) >= _confirmationHitsRequired)
        {
            State = TrackState.Confirmed;
        }
    }

    public void MarkMiss(long timestamp)
    {
        PredictTo(timestamp);
        MissCount++;
        _confidence = Math.Max(0.10f, _confidence * 0.90f);

        RecordScanResult(false);

        if (State == TrackState.Tentative && MissCount >= _lostAfterMisses)
        {
            State = TrackState.Deleted;
            return;
        }

        if (MissCount >= _deleteAfterMisses)
        {
            State = TrackState.Deleted;
            return;
        }

        if (MissCount >= _lostAfterMisses)
        {
            State = TrackState.Lost;
        }
    }

    public TrackSnapshot Snapshot(long timestamp)
    {
        var predicted = GetPredictedPoint(timestamp);
        return new TrackSnapshot(
            TrackId,
            predicted.X,
            predicted.Y,
            _vx,
            _vy,
            _confidence,
            State,
            HitCount,
            MissCount,
            timestamp);
    }

    private void RecordScanResult(bool matched)
    {
        _recentScanResults.Enqueue(matched);
        while (_recentScanResults.Count > _historyWindow)
        {
            _recentScanResults.Dequeue();
        }
    }
}
