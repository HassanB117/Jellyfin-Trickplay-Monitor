using Jellyfin.Plugin.TrickplayMonitor.Services;

namespace Jellyfin.Plugin.TrickplayMonitor.Tests;

public sealed class ProcessElapsedTrackerTests
{
    [Fact]
    public void ElapsedTimeUsesMonotonicClockAfterInitialBaseline()
    {
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 8, 16, 12, 0, 0, TimeSpan.Zero));
        var startedAt = time.GetUtcNow() - TimeSpan.FromMinutes(10);
        var tracker = new ProcessElapsedTracker(time, _ => startedAt);
        var key = new ProcessSampleKey(42, 1234, "%08d.jpg");

        Assert.Equal(600D, tracker.GetElapsedSeconds(key));

        time.AdvanceTimestamp(TimeSpan.FromSeconds(5));
        time.SetUtcNow(time.GetUtcNow() - TimeSpan.FromHours(1));

        Assert.Equal(605D, tracker.GetElapsedSeconds(key));
    }

    [Fact]
    public void MissingProcessStartReturnsUnknownElapsedTime()
    {
        var time = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var tracker = new ProcessElapsedTracker(time, _ => null);

        Assert.Null(tracker.GetElapsedSeconds(new ProcessSampleKey(42, 1234, "%08d.jpg")));
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private long _timestamp;
        private DateTimeOffset _utcNow;

        public ManualTimeProvider(DateTimeOffset utcNow)
        {
            _utcNow = utcNow;
        }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public override long GetTimestamp() => _timestamp;

        public void AdvanceTimestamp(TimeSpan duration) => _timestamp += duration.Ticks;

        public void SetUtcNow(DateTimeOffset value) => _utcNow = value;
    }
}
