namespace Jellyfin.Plugin.TrickplayMonitor.Models;

/// <summary>
/// Lightweight summary of stored Trickplay metadata.
/// </summary>
public sealed class TrickplayLibrarySummary
{
    /// <summary>
    /// Gets or sets a value indicating whether the summary was read successfully.
    /// </summary>
    public bool Available { get; set; }

    /// <summary>
    /// Gets or sets the number of non-virtual library videos.
    /// </summary>
    public int LibraryVideoCount { get; set; }

    /// <summary>
    /// Gets or sets the number of library videos with at least one Trickplay metadata record.
    /// </summary>
    public int VideosWithTrickplay { get; set; }

    /// <summary>
    /// Gets or sets the number of stored item-and-width Trickplay metadata records.
    /// </summary>
    public int StoredResolutionRecords { get; set; }

    /// <summary>
    /// Gets or sets configured target widths.
    /// </summary>
    public IReadOnlyList<int> ConfiguredWidths { get; set; } = [];

    /// <summary>
    /// Gets or sets a value indicating whether the metadata scan reached its safety limit.
    /// </summary>
    public bool Partial { get; set; }

    /// <summary>
    /// Gets or sets the time at which this summary was calculated.
    /// </summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets a non-fatal diagnostic message.
    /// </summary>
    public string? Diagnostic { get; set; }
}
