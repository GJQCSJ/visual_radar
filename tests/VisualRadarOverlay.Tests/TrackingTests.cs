using VisualRadarOverlay.Tracking;

namespace VisualRadarOverlay.Tests;

public sealed class TrackingTests
{
    [Fact]
    public void TrackerManager_ConfirmsTrack_AfterRepeatedMatches()
    {
        var trackerManager = new TrackerManager(gateRadius: 40f);
        const long start = 1_000;

        trackerManager.ApplyMeasurements([new Measurement(100, 100, 0.9f, 16, 4, 4, start)], start);
        trackerManager.ApplyMeasurements([new Measurement(104, 101, 0.9f, 16, 4, 4, start + 100)], start + 100);
        trackerManager.ApplyMeasurements([new Measurement(108, 102, 0.9f, 16, 4, 4, start + 200)], start + 200);

        var snapshot = Assert.Single(trackerManager.GetSnapshots(start + 200));
        Assert.Equal(TrackState.Confirmed, snapshot.State);
        Assert.True(snapshot.HitCount >= 3);
    }

    [Fact]
    public void TrackerManager_SkipsWeakSeeds_AndLimitsBirthsPerScan()
    {
        var trackerManager = new TrackerManager(
            gateRadius: 40f,
            minTrackSeedScore: 0.50f,
            maxBirthsPerScan: 2);
        const long timestamp = 1_000;

        trackerManager.ApplyMeasurements(
        [
            new Measurement(10, 10, 0.20f, 9, 3, 3, timestamp),
            new Measurement(20, 20, 0.95f, 9, 3, 3, timestamp),
            new Measurement(30, 30, 0.60f, 9, 3, 3, timestamp),
            new Measurement(40, 40, 0.75f, 9, 3, 3, timestamp),
        ], timestamp);

        var snapshots = trackerManager.GetSnapshots(timestamp);
        Assert.Equal(2, snapshots.Count);
        Assert.DoesNotContain(snapshots, snapshot => Math.Abs(snapshot.X - 10f) < 0.1f && Math.Abs(snapshot.Y - 10f) < 0.1f);
        Assert.Contains(snapshots, snapshot => Math.Abs(snapshot.X - 20f) < 0.1f && Math.Abs(snapshot.Y - 20f) < 0.1f);
        Assert.Contains(snapshots, snapshot => Math.Abs(snapshot.X - 40f) < 0.1f && Math.Abs(snapshot.Y - 40f) < 0.1f);
    }
}
