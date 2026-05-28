namespace VisualRadarOverlay.Tracking;

public sealed class MeasurementAssociator
{
    private readonly float _gateRadius;

    public MeasurementAssociator(float gateRadius)
    {
        if (gateRadius <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(gateRadius));
        }

        _gateRadius = gateRadius;
    }

    public AssociationResult Associate(IReadOnlyList<KalmanTrack> tracks, IReadOnlyList<Measurement> measurements, long timestamp)
    {
        var unmatchedTrackIndices = Enumerable.Range(0, tracks.Count).ToHashSet();
        var unmatchedMeasurementIndices = Enumerable.Range(0, measurements.Count).ToHashSet();
        var matches = new List<TrackMeasurementMatch>();

        while (unmatchedTrackIndices.Count > 0 && unmatchedMeasurementIndices.Count > 0)
        {
            TrackMeasurementMatch? best = null;

            foreach (var trackIndex in unmatchedTrackIndices)
            {
                var predicted = tracks[trackIndex].GetPredictedPoint(timestamp);

                foreach (var measurementIndex in unmatchedMeasurementIndices)
                {
                    var measurement = measurements[measurementIndex];
                    var dx = predicted.X - measurement.X;
                    var dy = predicted.Y - measurement.Y;
                    var distance = MathF.Sqrt((dx * dx) + (dy * dy));

                    if (distance > _gateRadius)
                    {
                        continue;
                    }

                    if (best is null || distance < best.Value.Distance)
                    {
                        best = new TrackMeasurementMatch(trackIndex, measurementIndex, distance);
                    }
                }
            }

            if (best is null)
            {
                break;
            }

            matches.Add(best.Value);
            unmatchedTrackIndices.Remove(best.Value.TrackIndex);
            unmatchedMeasurementIndices.Remove(best.Value.MeasurementIndex);
        }

        return new AssociationResult(
            matches,
            unmatchedTrackIndices.OrderBy(index => index).ToArray(),
            unmatchedMeasurementIndices.OrderBy(index => index).ToArray());
    }
}

public readonly record struct TrackMeasurementMatch(int TrackIndex, int MeasurementIndex, float Distance);

public readonly record struct AssociationResult(
    IReadOnlyList<TrackMeasurementMatch> Matches,
    IReadOnlyList<int> UnmatchedTracks,
    IReadOnlyList<int> UnmatchedMeasurements);
