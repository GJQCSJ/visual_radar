namespace VisualRadarOverlay.Tracking;

public sealed class TrackerManager
{
    private readonly object _sync = new();
    private readonly List<KalmanTrack> _tracks = new();
    private readonly MeasurementAssociator _associator;
    private readonly int _confirmationHitsRequired;
    private readonly int _historyWindow;
    private readonly int _lostAfterMisses;
    private readonly int _deleteAfterMisses;
    private readonly float _minTrackSeedScore;
    private readonly int _maxBirthsPerScan;
    private int _nextTrackId = 1;

    public TrackerManager(
        float gateRadius = 72f,
        int confirmationHitsRequired = 3,
        int historyWindow = 5,
        int lostAfterMisses = 3,
        int deleteAfterMisses = 8,
        float minTrackSeedScore = 0.36f,
        int maxBirthsPerScan = 12)
    {
        _associator = new MeasurementAssociator(gateRadius);
        _confirmationHitsRequired = confirmationHitsRequired;
        _historyWindow = historyWindow;
        _lostAfterMisses = lostAfterMisses;
        _deleteAfterMisses = deleteAfterMisses;
        _minTrackSeedScore = Math.Clamp(minTrackSeedScore, 0f, 1f);
        _maxBirthsPerScan = Math.Max(1, maxBirthsPerScan);
    }

    public int LiveTrackCount
    {
        get
        {
            lock (_sync)
            {
                return _tracks.Count(track => track.State != TrackState.Deleted);
            }
        }
    }

    public void ApplyMeasurements(IReadOnlyList<Measurement> measurements, long timestamp)
    {
        lock (_sync)
        {
            foreach (var track in _tracks)
            {
                track.PredictTo(timestamp);
            }

            var association = _associator.Associate(_tracks, measurements, timestamp);

            foreach (var match in association.Matches)
            {
                _tracks[match.TrackIndex].Correct(measurements[match.MeasurementIndex]);
            }

            foreach (var trackIndex in association.UnmatchedTracks)
            {
                _tracks[trackIndex].MarkMiss(timestamp);
            }

            var birthsCreated = 0;
            foreach (var measurementIndex in association.UnmatchedMeasurements
                         .OrderByDescending(index => measurements[index].Score)
                         .ThenBy(index => index))
            {
                var seed = measurements[measurementIndex];
                if (seed.Score < _minTrackSeedScore)
                {
                    continue;
                }

                if (birthsCreated >= _maxBirthsPerScan)
                {
                    break;
                }

                _tracks.Add(new KalmanTrack(
                    _nextTrackId++,
                    seed,
                    _confirmationHitsRequired,
                    _historyWindow,
                    _lostAfterMisses,
                    _deleteAfterMisses));
                birthsCreated++;
            }

            _tracks.RemoveAll(track => track.State == TrackState.Deleted);
        }
    }

    public void PredictTo(long timestamp)
    {
        lock (_sync)
        {
            foreach (var track in _tracks)
            {
                track.PredictTo(timestamp);
            }
        }
    }

    public IReadOnlyList<TrackSnapshot> GetSnapshots(long timestamp)
    {
        lock (_sync)
        {
            return _tracks
                .Where(track => track.State != TrackState.Deleted)
                .Select(track => track.Snapshot(timestamp))
                .OrderBy(snapshot => snapshot.TrackId)
                .ToArray();
        }
    }
}
