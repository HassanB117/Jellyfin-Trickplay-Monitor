namespace Jellyfin.Plugin.TrickplayMonitor.Services;

/// <summary>
/// Calculates effective Trickplay widths using Jellyfin's width-capping rules.
/// </summary>
internal static class TrickplayResolutionPlanner
{
    /// <summary>
    /// Gets distinct effective widths while preserving configured order.
    /// </summary>
    /// <param name="configuredWidths">Configured Trickplay widths.</param>
    /// <param name="sourceWidth">Source-video width, when known.</param>
    /// <returns>Distinct positive even widths.</returns>
    public static int[] GetEffectiveWidths(IEnumerable<int> configuredWidths, int? sourceWidth)
    {
        int? cappedSourceWidth = sourceWidth is > 0 ? MakeEven(sourceWidth.Value) : null;
        return configuredWidths
            .Where(width => width > 0)
            .Select(MakeEven)
            .Where(width => width > 0)
            .Select(width => cappedSourceWidth is > 0 ? Math.Min(width, cappedSourceWidth.Value) : width)
            .Distinct()
            .ToArray();
    }

    /// <summary>
    /// Determines the active width from parsed process data or generation order.
    /// </summary>
    /// <param name="parsedWidth">Width parsed from FFmpeg, when available.</param>
    /// <param name="targetWidths">Effective target widths.</param>
    /// <param name="completedWidths">Widths already present in metadata.</param>
    /// <returns>Current width, when it can be determined.</returns>
    public static int? GetCurrentWidth(
        int? parsedWidth,
        IReadOnlyList<int> targetWidths,
        IReadOnlySet<int> completedWidths)
    {
        if (parsedWidth is > 0 && targetWidths.Contains(parsedWidth.Value))
        {
            return parsedWidth;
        }

        foreach (var width in targetWidths)
        {
            if (!completedWidths.Contains(width))
            {
                return width;
            }
        }

        return targetWidths.Count == 1 ? targetWidths[0] : null;
    }

    /// <summary>
    /// Determines whether metadata proves that the observed extraction completed.
    /// </summary>
    public static bool IsNewCompletion(
        int currentWidth,
        IReadOnlySet<int> baselineWidths,
        IReadOnlyDictionary<int, int> metadata,
        IReadOnlyList<int> targetWidths)
        => !baselineWidths.Contains(currentWidth)
            && metadata.GetValueOrDefault(currentWidth) > 0
            && targetWidths.Count > 0
            && targetWidths.All(metadata.ContainsKey);

    private static int MakeEven(int width) => 2 * (width / 2);
}
