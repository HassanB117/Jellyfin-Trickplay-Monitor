using System.Globalization;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.TrickplayMonitor.Services;

/// <summary>
/// Parses the distinctive FFmpeg command emitted by Jellyfin 10.11 trickplay extraction.
/// </summary>
internal static partial class TrickplayProcessParser
{
    private const double MaximumSaneFramesPerSecond = 10D;

    /// <summary>
    /// Attempts to parse a Jellyfin trickplay extraction command.
    /// </summary>
    /// <param name="pid">Process identifier.</param>
    /// <param name="processStartTicks">Linux process start token from procfs.</param>
    /// <param name="args">Null-delimited process arguments.</param>
    /// <param name="jellyfinTempDirectory">Configured Jellyfin temporary directory.</param>
    /// <param name="process">Parsed process information.</param>
    /// <returns><see langword="true" /> when the command matches Jellyfin trickplay extraction.</returns>
    public static bool TryParse(
        int pid,
        ulong processStartTicks,
        string[] args,
        string jellyfinTempDirectory,
        out TrickplayProcessInfo? process)
    {
        process = null;

        if (args.Length < 3 || !IsFfmpegExecutable(args[0]))
        {
            return false;
        }

        var outputPattern = UnwrapMatchingQuotes(args[^1]);
        if (!HasArgumentPairAt(args, args.Length - 3, "-f", "image2")
            || !OutputFileMatcher.TryCreate(outputPattern, out var outputMatcher)
            || outputMatcher is null
            || !IsWithinDirectory(outputPattern, jellyfinTempDirectory))
        {
            return false;
        }

        if (!HasArgument(args, "-an")
            || !HasArgument(args, "-sn")
            || !HasMjpegEncoder(args, args.Length - 3))
        {
            return false;
        }

        var inputValue = FindLastArgumentValue(args, "-i", args.Length - 3);
        var filter = FindLastArgumentValue(args, "-vf", args.Length - 3)
            ?? FindLastArgumentValue(args, "-filter:v", args.Length - 3);
        if (string.IsNullOrWhiteSpace(inputValue) || string.IsNullOrWhiteSpace(filter))
        {
            return false;
        }

        var inputPath = NormalizeInputPath(inputValue);
        var fpsMatch = FramesPerSecondRegex().Match(filter);
        if (string.IsNullOrWhiteSpace(inputPath)
            || !fpsMatch.Success
            || !double.TryParse(
                fpsMatch.Groups["fps"].Value,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var framesPerSecond)
            || !double.IsFinite(framesPerSecond)
            || framesPerSecond <= 0D
            || framesPerSecond > MaximumSaneFramesPerSecond)
        {
            return false;
        }

        var outputDirectory = Path.GetDirectoryName(outputPattern);
        if (string.IsNullOrWhiteSpace(outputDirectory))
        {
            return false;
        }

        process = new TrickplayProcessInfo(
            pid,
            processStartTicks,
            inputPath,
            outputPattern,
            outputDirectory,
            outputMatcher,
            framesPerSecond,
            TryParseActualWidth(filter),
            HasArgumentPair(args, "-skip_frame", "nokey"));
        return true;
    }

    private static bool IsFfmpegExecutable(string value)
    {
        var normalized = value.Replace('\\', '/');
        var separator = normalized.LastIndexOf('/');
        var fileName = separator >= 0 ? normalized[(separator + 1)..] : normalized;
        return string.Equals(fileName, "ffmpeg", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, "ffmpeg.exe", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasMjpegEncoder(string[] args, int exclusiveEnd)
    {
        var encoder = FindLastArgumentValue(args, "-c:v", exclusiveEnd);
        return encoder?.StartsWith("mjpeg", StringComparison.OrdinalIgnoreCase) == true;
    }

    private static bool HasArgument(string[] args, string value)
        => Array.Exists(args, arg => string.Equals(arg, value, StringComparison.Ordinal));

    private static bool HasArgumentPair(string[] args, string key, string value)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (HasArgumentPairAt(args, i, key, value))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasArgumentPairAt(string[] args, int index, string key, string value)
        => index >= 0
            && index + 1 < args.Length
            && string.Equals(args[index], key, StringComparison.Ordinal)
            && string.Equals(args[index + 1], value, StringComparison.OrdinalIgnoreCase);

    private static string? FindLastArgumentValue(string[] args, string key, int exclusiveEnd)
    {
        for (var i = Math.Min(exclusiveEnd, args.Length - 1) - 1; i >= 0; i--)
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
        var result = value;
        if (result.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            result = result[5..];
        }

        return UnwrapMatchingQuotes(result);
    }

    private static string UnwrapMatchingQuotes(string value)
    {
        if (value.Length >= 2
            && ((value[0] == '"' && value[^1] == '"')
                || (value[0] == '\'' && value[^1] == '\'')))
        {
            return value[1..^1];
        }

        return value;
    }

    private static int? TryParseActualWidth(string filter)
    {
        var match = SoftwareScaleWidthRegex().Match(filter);
        if (!match.Success)
        {
            match = HardwareScaleWidthRegex().Match(filter);
        }

        return match.Success
            && int.TryParse(match.Groups["width"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var width)
            && width > 0
                ? width
                : null;
    }

    private static bool IsWithinDirectory(string path, string directory)
    {
        try
        {
            var fullPath = Path.GetFullPath(path);
            var fullDirectory = Path.GetFullPath(directory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            var comparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            return fullPath.StartsWith(fullDirectory, comparison);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }

    [GeneratedRegex(@"(?:^|,)\s*fps=(?:fps=)?(?<fps>[0-9]+(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?)", RegexOptions.CultureInvariant)]
    private static partial Regex FramesPerSecondRegex();

    [GeneratedRegex(@"(?:^|,)scale=trunc\(min\(max\(iw\\,ih\*\(a\*sar\)\)\\,(?<width>[1-9][0-9]*)\)/2\)\*2:", RegexOptions.CultureInvariant)]
    private static partial Regex SoftwareScaleWidthRegex();

    [GeneratedRegex(@"(?:^|,)(?:scale_[a-z0-9]+|libplacebo)=(?:[^,]*:)?w=(?<width>[1-9][0-9]*)(?::|,|$)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex HardwareScaleWidthRegex();
}

/// <summary>
/// Parsed Jellyfin trickplay FFmpeg process.
/// </summary>
/// <param name="ProcessId">Process identifier.</param>
/// <param name="ProcessStartTicks">Linux process start token.</param>
/// <param name="InputPath">Input media path.</param>
/// <param name="OutputPattern">Numbered JPEG output pattern.</param>
/// <param name="OutputDirectory">Temporary output directory.</param>
/// <param name="OutputMatcher">Generated-file matcher.</param>
/// <param name="FramesPerSecond">Extraction rate.</param>
/// <param name="ActualWidth">Actual thumbnail width parsed from the filter, when present.</param>
/// <param name="KeyFrameOnly">Whether non-keyframes are skipped.</param>
internal sealed record TrickplayProcessInfo(
    int ProcessId,
    ulong ProcessStartTicks,
    string InputPath,
    string OutputPattern,
    string OutputDirectory,
    OutputFileMatcher OutputMatcher,
    double FramesPerSecond,
    int? ActualWidth,
    bool KeyFrameOnly)
{
    /// <summary>
    /// Gets the stable sampling identity for this process invocation.
    /// </summary>
    public ProcessSampleKey SampleKey => new(ProcessId, ProcessStartTicks, OutputPattern);
}

/// <summary>
/// Matches files generated by a numbered FFmpeg output pattern.
/// </summary>
internal sealed partial class OutputFileMatcher
{
    private readonly Regex _fileNameRegex;

    private OutputFileMatcher(string searchPattern, Regex fileNameRegex)
    {
        SearchPattern = searchPattern;
        _fileNameRegex = fileNameRegex;
    }

    /// <summary>
    /// Gets the filesystem enumeration pattern.
    /// </summary>
    public string SearchPattern { get; }

    /// <summary>
    /// Attempts to create a matcher for an FFmpeg decimal sequence pattern.
    /// </summary>
    /// <param name="outputPattern">Full output pattern.</param>
    /// <param name="matcher">Created matcher.</param>
    /// <returns><see langword="true" /> for a supported numbered JPEG pattern.</returns>
    public static bool TryCreate(string outputPattern, out OutputFileMatcher? matcher)
    {
        matcher = null;
        var fileName = Path.GetFileName(outputPattern);
        var match = SequencePatternRegex().Match(fileName);
        if (!match.Success)
        {
            return false;
        }

        var prefix = match.Groups["prefix"].Value;
        var suffix = match.Groups["suffix"].Value;
        var widthText = match.Groups["width"].Value;
        var digitExpression = string.IsNullOrEmpty(widthText)
            ? @"[0-9]+"
            : "[0-9]{" + widthText + "}";
        var regex = new Regex(
            "^" + Regex.Escape(prefix) + digitExpression + Regex.Escape(suffix) + "$",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
            TimeSpan.FromMilliseconds(100));
        matcher = new OutputFileMatcher("*" + suffix, regex);
        return true;
    }

    /// <summary>
    /// Determines whether a file belongs to the output sequence.
    /// </summary>
    /// <param name="fileName">File name, without a directory.</param>
    /// <returns><see langword="true" /> when the file matches.</returns>
    public bool IsMatch(string fileName) => _fileNameRegex.IsMatch(fileName);

    [GeneratedRegex(@"^(?<prefix>[^%]*)%(?:0(?<width>[1-9][0-9]*))?d(?<suffix>\.jpg)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex SequencePatternRegex();
}

/// <summary>
/// Stable identity for a sampled process invocation.
/// </summary>
/// <param name="ProcessId">Process identifier.</param>
/// <param name="ProcessStartTicks">Linux process start token.</param>
/// <param name="OutputPattern">FFmpeg output pattern.</param>
internal readonly record struct ProcessSampleKey(int ProcessId, ulong ProcessStartTicks, string OutputPattern);
