using Jellyfin.Plugin.TrickplayMonitor.Services;

namespace Jellyfin.Plugin.TrickplayMonitor.Tests;

public sealed class RollingRateTrackerTests
{
    private static readonly ProcessSampleKey SampleKey = new(42, 1234, "%08d.jpg");

    [Fact]
    public void RateWarmsUpForFiveSeconds()
    {
        var time = new ManualTimeProvider();
        var tracker = new RollingRateTracker(time);

        Assert.Null(tracker.AddSample(SampleKey, 0));
        time.Advance(TimeSpan.FromSeconds(4));
        Assert.Null(tracker.AddSample(SampleKey, 8));
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(2D, tracker.AddSample(SampleKey, 10));
    }

    [Fact]
    public void ZeroProgressWindowReportsStallInsteadOfLifetimeAverage()
    {
        var time = new ManualTimeProvider();
        var tracker = new RollingRateTracker(time);

        Assert.Null(tracker.AddSample(SampleKey, 20));
        time.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(0D, tracker.AddSample(SampleKey, 20));
    }

    [Fact]
    public void DecreasingFrameCountResetsSamples()
    {
        var time = new ManualTimeProvider();
        var tracker = new RollingRateTracker(time);

        Assert.Null(tracker.AddSample(SampleKey, 10));
        time.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(2D, tracker.AddSample(SampleKey, 20));
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Null(tracker.AddSample(SampleKey, 1));
    }

    [Fact]
    public void DecreaseResetsEvenWhenCountRemainsAboveOldestSample()
    {
        var time = new ManualTimeProvider();
        var tracker = new RollingRateTracker(time);

        Assert.Null(tracker.AddSample(SampleKey, 0));
        time.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(4D, tracker.AddSample(SampleKey, 20));
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Null(tracker.AddSample(SampleKey, 10));
    }

    [Fact]
    public void RecentHistoricProgressDoesNotHideCurrentStall()
    {
        var time = new ManualTimeProvider();
        var tracker = new RollingRateTracker(time);

        Assert.Null(tracker.AddSample(SampleKey, 0));
        time.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(4D, tracker.AddSample(SampleKey, 20));
        time.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(0D, tracker.AddSample(SampleKey, 20));
    }

    [Fact]
    public void NewProcessStartTokenDoesNotReuseOldRate()
    {
        var time = new ManualTimeProvider();
        var tracker = new RollingRateTracker(time);

        Assert.Null(tracker.AddSample(SampleKey, 10));
        time.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(2D, tracker.AddSample(SampleKey, 20));

        var reusedPid = SampleKey with { ProcessStartTicks = 9999 };
        Assert.Null(tracker.AddSample(reusedPid, 3));
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private long _timestamp;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _timestamp;

        public void Advance(TimeSpan duration) => _timestamp += duration.Ticks;
    }
}
