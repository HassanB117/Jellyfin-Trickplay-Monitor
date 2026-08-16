using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.TrickplayMonitor.Models;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.TrickplayMonitor.Services;

/// <summary>
/// Detects Jellyfin trickplay FFmpeg processes and calculates live per-item progress.
/// </summary>
public sealed partial class TrickplayMonitorService
{
    private static readonly TimeSpan SampleWindow = TimeSpan.FromSeconds(60);
    private readonly ILibraryManager _libraryManager;
    private readonly ILogger<TrickplayMonitorService> _logger;
    private readonly object _sync = new();
    private readonly Dictionary<int, Queue<RateSample>> _samples = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="TrickplayMonitorService"/> class.
    /// </summary>
    /// <param name="libraryManager">Jellyfin library manager.</param>
    /// <param name="logger">Logger.</param>
    public TrickplayMonitorService(
        ILibraryManager libraryManager,
        ILogger<TrickplayMonitorService> logger)
    {
        _libraryManager = libraryManager;
        _logger = logger;
    }

    /// <summary>
    /// Gets the current trickplay generation status.
    /// </summary>
    /// <returns>Current trickplay status.</returns>
    public TrickplayStatus GetStatus()
    {
        if (!OperatingSystem.IsLinux())
        {
            return new TrickplayStatus
            {
                Active = false,
                Diagnostic = "v0.1 process detection currently supports Linux Jellyfin servers."
            };
        }

        ActiveJob? job;
        try
        {
            job = FindActiveJob();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed while scanning for an active trickplay process.");
            return new TrickplayStatus
            {
                Active = false,
                Diagnostic = "Unable to inspect Linux process information."
            };
        }

        if (job is null)
        {
            CleanupSamples(activePid: null);
            return new TrickplayStatus { Active = false };
        }

        var status = new TrickplayStatus
        {
            Active = true,
            ProcessId = job.ProcessId,
            InputPath = job.InputPath,
            TempDirectory = job.TempDirectory,
            ImageIntervalSeconds = 1D / job.FramesPerSecond
        };

        var item = _libraryManager.FindByPath(job.InputPath, false);
        if (item is not null)
        {
            status.ItemId = item.Id;
            status.ItemName = item.Name;
            status.ProductionYear = item.ProductionYear;

            if (item.RunTimeTicks is > 0)
            {
                var durationSeconds = TimeSpan.FromTicks(item.RunTimeTicks.Value).TotalSeconds;
                status.ExpectedFrames = Math.Max(
                    1,
                    (long)Math.Ceiling(durationSeconds * job.FramesPerSecond));
            }
        }
        else
        {
            status.ItemName = Path.GetFileNameWithoutExtension(job.InputPath);
            status.Diagnostic = "Input path was detected, but Jellyfin did not resolve it to a library item.";
        }

        status.GeneratedFrames = CountGeneratedFrames(job.TempDirectory);

        var elapsedSeconds = GetProcessElapsedSeconds(job.ProcessId);
        status.ElapsedSeconds = elapsedSeconds;

        var rate = CalculateRate(job.ProcessId, status.GeneratedFrames, elapsedSeconds);
        status.ImagesPerSecond = rate;

        if (status.ExpectedFrames is > 0)
        {
            status.ProgressPercent = Math.Clamp(
                status.GeneratedFrames * 100D / status.ExpectedFrames.Value,
                0D,
                100D);

            if (rate is > 0)
            {
                var remainingFrames = Math.Max(0, status.ExpectedFrames.Value - status.GeneratedFrames);
                status.EtaSeconds = remainingFrames / rate.Value;
            }
        }

        CleanupSamples(job.ProcessId);
        return status;
    }

    private ActiveJob? FindActiveJob()
    {
        ActiveJob? oldestJob = null;
        DateTime? oldestStartTime = null;

        foreach (var processDirectory in Directory.EnumerateDirectories("/proc"))
        {
            var name = Path.GetFileName(processDirectory);
            if (!int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var pid))
            {
                continue;
            }

            string[] args;
            try
            {
                args = ReadProcessArguments(processDirectory);
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            if (!TryParseTrickplayArguments(pid, args, out var job))
            {
                continue;
            }

            DateTime startTime;
            try
            {
                using var process = Process.GetProcessById(pid);
                startTime = process.StartTime.ToUniversalTime();
            }
            catch
            {
                startTime = DateTime.UtcNow;
            }

            if (oldestJob is null || oldestStartTime is null || startTime < oldestStartTime.Value)
            {
                oldestJob = job;
                oldestStartTime = startTime;
            }
        }

        return oldestJob;
    }

    private static string[] ReadProcessArguments(string processDirectory)
    {
        var cmdlinePath = Path.Combine(processDirectory, "cmdline");
        var raw = File.ReadAllText(cmdlinePath);

        return raw
            .Split('\0', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static bool TryParseTrickplayArguments(
        int pid,
        string[] args,
        out ActiveJob? job)
    {
        job = null;

        if (args.Length < 2 || !Path.GetFileName(args[0]).Contains("ffmpeg", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!HasArgumentPair(args, "-f", "image2"))
        {
            return false;
        }

        var outputPattern = args[^1];
        if (!outputPattern.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
            || !outputPattern.Contains('%', StringComparison.Ordinal))
        {
            return false;
        }

        var inputIndex = Array.IndexOf(args, "-i");
        if (inputIndex < 0 || inputIndex + 1 >= args.Length)
        {
            return false;
        }

        var inputPath = NormalizeInputPath(args[inputIndex + 1]);
        if (string.IsNullOrWhiteSpace(inputPath))
        {
            return false;
        }

        var filter = FindArgumentValue(args, "-vf")
            ?? FindArgumentValue(args, "-filter:v");

        if (string.IsNullOrWhiteSpace(filter))
        {
            return false;
        }

        var fpsMatch = FramesPerSecondRegex().Match(filter);
        if (!fpsMatch.Success
            || !double.TryParse(
                fpsMatch.Groups["fps"].Value,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var fps)
            || fps <= 0)
        {
            return false;
        }

        var tempDirectory = Path.GetDirectoryName(outputPattern);
        if (string.IsNullOrWhiteSpace(tempDirectory))
        {
            return false;
        }

        job = new ActiveJob(pid, inputPath, tempDirectory, fps);
        return true;
    }

    private static bool HasArgumentPair(string[] args, string key, string value)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], key, StringComparison.Ordinal)
                && string.Equals(args[i + 1], value, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string? FindArgumentValue(string[] args, string key)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], key, StringComparison.Ordinal))
            {
                return args[i + 1];
            }
        }

        return null;
    }

    private static string NormalizeInputPath(string value)
    {
        var result = value.Trim();

        if (result.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            result = result[5..];
        }

        return result.Trim('"', '\'');
    }

    private static long CountGeneratedFrames(string directory)
    {
        try
        {
            if (!Directory.Exists(directory))
            {
                return 0;
            }

            return Directory.EnumerateFiles(directory, "*.jpg", SearchOption.TopDirectoryOnly).LongCount();
        }
        catch (IOException)
        {
            return 0;
        }
        catch (UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static double? GetProcessElapsedSeconds(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return Math.Max(0D, (DateTime.Now - process.StartTime).TotalSeconds);
        }
        catch
        {
            return null;
        }
    }

    private double? CalculateRate(int pid, long generatedFrames, double? processElapsedSeconds)
    {
        lock (_sync)
        {
            if (!_samples.TryGetValue(pid, out var queue))
            {
                queue = new Queue<RateSample>();
                _samples[pid] = queue;
            }

            var now = DateTime.UtcNow;
            queue.Enqueue(new RateSample(now, generatedFrames));

            while (queue.Count > 1 && now - queue.Peek().Timestamp > SampleWindow)
            {
                queue.Dequeue();
            }

            if (queue.Count >= 2)
            {
                var first = queue.Peek();
                var elapsed = (now - first.Timestamp).TotalSeconds;
                var generated = generatedFrames - first.GeneratedFrames;

                if (elapsed >= 5 && generated > 0)
                {
                    return generated / elapsed;
                }
            }

            if (processElapsedSeconds is > 0 && generatedFrames > 0)
            {
                return generatedFrames / processElapsedSeconds.Value;
            }

            return null;
        }
    }

    private void CleanupSamples(int? activePid)
    {
        lock (_sync)
        {
            foreach (var pid in _samples.Keys.Where(pid => pid != activePid).ToArray())
            {
                _samples.Remove(pid);
            }
        }
    }

    [GeneratedRegex(@"(?:^|,)\s*fps=(?<fps>[0-9]+(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?)", RegexOptions.CultureInvariant)]
    private static partial Regex FramesPerSecondRegex();

    private sealed record ActiveJob(
        int ProcessId,
        string InputPath,
        string TempDirectory,
        double FramesPerSecond);

    private sealed record RateSample(DateTime Timestamp, long GeneratedFrames);
}
