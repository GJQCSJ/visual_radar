using VisualRadarOverlay.Capture;

namespace VisualRadarOverlay.Tests;

public sealed class IntegrationSmokeTests
{
    [Fact]
    public void LatestFrameSlot_ExposesNewestPublishedFrame()
    {
        var latestFrameSlot = new LatestFrameSlot();
        var pool = new FrameBufferPool(64, 64);

        var first = pool.RentNext(DateTimeOffset.UtcNow);
        var second = pool.RentNext(DateTimeOffset.UtcNow.AddMilliseconds(16));

        latestFrameSlot.Publish(first);
        latestFrameSlot.Publish(second);

        Assert.True(latestFrameSlot.TryGetLatest(out var latest));
        Assert.Equal(second.Version, latest.Version);
    }
}
