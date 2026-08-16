using System.ComponentModel;
using System.Diagnostics;

namespace Jellyfin.Plugin.TrickplayMonitor.Services;

/// <summary>
/// Tracks process age from one wall-clock baseline using monotonic elapsed time thereafter.
/// </summary>
internal sealed class ProcessElapsedTracker
{
    private readonly Dictionary<ProcessSampleKey, ElapsedBaseline> _baselines = new();
    private readonly Func<int, DateTimeOffset?> _processStartProvider;
    private readonly object _sync = new();
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="ProcessElapsedTracker" /> class.
    /// </summary>
    /// <param name="timeProvider">Time provider.</param>
    public ProcessElapsedTracker(TimeProvider timeProvider)
        : this(timeProvider, GetProcessStartTimeUtc)
    {
    }

    internal ProcessElapsedTracker(
        TimeProvider timeProvider,
        Func<int, DateTimeOffset?> processStartProvider)
    {
        _timeProvider = timeProvider;
        _processStartProvider = processStartProvider;
    }

    /// <summary>
    /// Gets process age in seconds.
    /// </summary>
    /// <param name="key">Process invocation identity.</param>
    /// <returns>Process age, or <see langword="null" /> when the process disappeared.</returns>
    public double? GetElapsedSeconds(ProcessSampleKey key)
    {
        lock (_sync)
        {
            var timestamp = _timeProvider.GetTimestamp();
            if (!_baselines.TryGetValue(key, out var baseline))
            {
                var startedAt = _processStartProvider(key.ProcessId);
                if (startedAt is null)
                {
                    return null;
                }

                baseline = new ElapsedBaseline(
                    timestamp,
                    Math.Max(0D, (_timeProvider.GetUtcNow() - startedAt.Value).TotalSeconds));
                _baselines[key] = baseline;
            }

            return baseline.InitialElapsedSeconds
                + _timeProvider.GetElapsedTime(baseline.Timestamp, timestamp).TotalSeconds;
        }
    }

    /// <summary>
    /// Removes baselines for inactive process invocations.
    /// </summary>
    /// <param name="activeKey">Currently active invocation, if any.</param>
    public void Cleanup(ProcessSampleKey? activeKey)
    {
        lock (_sync)
        {
            foreach (var key in _baselines.Keys.Where(key => key != activeKey).ToArray())
            {
                _baselines.Remove(key);
            }
        }
    }

    private static DateTimeOffset? GetProcessStartTimeUtc(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return new DateTimeOffset(process.StartTime.ToUniversalTime());
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return null;
        }
    }

    private sealed record ElapsedBaseline(long Timestamp, double InitialElapsedSeconds);
}
