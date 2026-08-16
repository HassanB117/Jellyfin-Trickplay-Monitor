namespace Jellyfin.Plugin.TrickplayMonitor.Services;

/// <summary>
/// Tracks rolling generation rates using a monotonic clock.
/// </summary>
internal sealed class RollingRateTracker
{
    private static readonly TimeSpan MinimumSampleDuration = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan SampleWindow = TimeSpan.FromSeconds(60);
    private readonly object _sync = new();
    private readonly Dictionary<ProcessSampleKey, RateState> _samples = new();
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="RollingRateTracker" /> class.
    /// </summary>
    /// <param name="timeProvider">Time provider.</param>
    public RollingRateTracker(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Adds a sample and calculates a rolling rate when enough time has elapsed.
    /// </summary>
    /// <param name="key">Process invocation identity.</param>
    /// <param name="generatedFrames">Current generated count.</param>
    /// <returns>Images per second, zero for a measured stall, or <see langword="null" /> while warming up.</returns>
    public double? AddSample(ProcessSampleKey key, long generatedFrames)
    {
        lock (_sync)
        {
            var now = _timeProvider.GetTimestamp();
            if (!_samples.TryGetValue(key, out var state))
            {
                state = new RateState(generatedFrames, now);
                _samples[key] = state;
            }

            if (generatedFrames < state.LastGeneratedFrames)
            {
                state.Samples.Clear();
                state.LastProgressTimestamp = now;
            }

            if (generatedFrames > state.LastGeneratedFrames)
            {
                state.LastProgressTimestamp = now;
            }

            state.LastGeneratedFrames = generatedFrames;
            state.Samples.Enqueue(new RateSample(now, generatedFrames));

            while (state.Samples.Count > 1
                   && _timeProvider.GetElapsedTime(state.Samples.Peek().Timestamp, now) > SampleWindow)
            {
                state.Samples.Dequeue();
            }

            if (_timeProvider.GetElapsedTime(state.LastProgressTimestamp, now) >= MinimumSampleDuration)
            {
                return 0D;
            }

            if (state.Samples.Count < 2)
            {
                return null;
            }

            var first = state.Samples.Peek();
            var elapsed = _timeProvider.GetElapsedTime(first.Timestamp, now);
            if (elapsed < MinimumSampleDuration || elapsed <= TimeSpan.Zero)
            {
                return null;
            }

            var generated = generatedFrames - first.GeneratedFrames;
            return generated <= 0 ? 0D : generated / elapsed.TotalSeconds;
        }
    }

    /// <summary>
    /// Removes samples from process invocations that are no longer active.
    /// </summary>
    /// <param name="activeKey">Currently active invocation, if any.</param>
    public void Cleanup(ProcessSampleKey? activeKey)
    {
        lock (_sync)
        {
            foreach (var key in _samples.Keys.Where(key => key != activeKey).ToArray())
            {
                _samples.Remove(key);
            }
        }
    }

    private sealed class RateState
    {
        public RateState(long lastGeneratedFrames, long lastProgressTimestamp)
        {
            LastGeneratedFrames = lastGeneratedFrames;
            LastProgressTimestamp = lastProgressTimestamp;
        }

        public long LastGeneratedFrames { get; set; }

        public long LastProgressTimestamp { get; set; }

        public Queue<RateSample> Samples { get; } = new();
    }

    private sealed record RateSample(long Timestamp, long GeneratedFrames);
}
