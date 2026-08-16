namespace Jellyfin.Plugin.TrickplayMonitor.Services;

/// <summary>
/// Calculates estimated trickplay extraction totals and progress.
/// </summary>
internal static class TrickplayProgressCalculator
{
    /// <summary>
    /// Estimates the number of images produced by interval extraction.
    /// </summary>
    /// <param name="runTimeTicks">Media runtime in ticks.</param>
    /// <param name="framesPerSecond">FFmpeg extraction rate.</param>
    /// <returns>The estimated frame count, or <see langword="null" /> for invalid input.</returns>
    public static long? EstimateExpectedFrames(long? runTimeTicks, double framesPerSecond)
    {
        if (runTimeTicks is not > 0
            || !double.IsFinite(framesPerSecond)
            || framesPerSecond <= 0D)
        {
            return null;
        }

        var durationSeconds = TimeSpan.FromTicks(runTimeTicks.Value).TotalSeconds;
        var estimate = Math.Ceiling(durationSeconds * framesPerSecond);
        if (!double.IsFinite(estimate) || estimate <= 0D || estimate > long.MaxValue)
        {
            return null;
        }

        return Math.Max(1, (long)estimate);
    }

    /// <summary>
    /// Calculates bounded extraction progress.
    /// </summary>
    /// <param name="generatedFrames">Generated image count.</param>
    /// <param name="expectedFrames">Estimated final image count.</param>
    /// <returns>Percentage in the inclusive range 0 through 100, or <see langword="null" />.</returns>
    public static double? CalculateProgress(long generatedFrames, long? expectedFrames)
    {
        if (expectedFrames is not > 0)
        {
            return null;
        }

        return Math.Clamp(generatedFrames * 100D / expectedFrames.Value, 0D, 100D);
    }

    /// <summary>
    /// Calculates estimated remaining extraction time.
    /// </summary>
    /// <param name="generatedFrames">Generated image count.</param>
    /// <param name="expectedFrames">Estimated final image count.</param>
    /// <param name="imagesPerSecond">Measured rolling rate.</param>
    /// <returns>Estimated seconds remaining, or <see langword="null" />.</returns>
    public static double? CalculateEta(long generatedFrames, long? expectedFrames, double? imagesPerSecond)
    {
        if (expectedFrames is not > 0
            || imagesPerSecond is not > 0D
            || !double.IsFinite(imagesPerSecond.Value))
        {
            return null;
        }

        var remainingFrames = Math.Max(0, expectedFrames.Value - generatedFrames);
        return remainingFrames / imagesPerSecond.Value;
    }
}
