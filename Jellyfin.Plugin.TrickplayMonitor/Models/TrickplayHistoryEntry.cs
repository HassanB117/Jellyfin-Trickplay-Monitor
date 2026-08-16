using System.Diagnostics.CodeAnalysis;

namespace Jellyfin.Plugin.TrickplayMonitor.Models;

/// <summary>
/// Bounded record of an observed Trickplay generation outcome.
/// </summary>
public sealed class TrickplayHistoryEntry
{
    /// <summary>
    /// Gets or sets the Jellyfin item id.
    /// </summary>
    public Guid? ItemId { get; set; }

    /// <summary>
    /// Gets or sets the item display name.
    /// </summary>
    public string ItemName { get; set; } = "Unknown item";

    /// <summary>
    /// Gets or sets the production year.
    /// </summary>
    public int? ProductionYear { get; set; }

    /// <summary>
    /// Gets or sets the approximate generation start time.
    /// </summary>
    public DateTimeOffset StartedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the time the outcome was observed.
    /// </summary>
    public DateTimeOffset FinishedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the observed generation duration in seconds.
    /// </summary>
    public double DurationSeconds { get; set; }

    /// <summary>
    /// Gets or sets the outcome: Completed or Unknown.
    /// </summary>
    public string Result { get; set; } = "Unknown";

    /// <summary>
    /// Gets or sets metadata-confirmed widths.
    /// </summary>
    [SuppressMessage("Performance", "CA1819", Justification = "A concrete collection is required for plugin configuration serialization.")]
    public int[] Widths { get; set; } = [];

    /// <summary>
    /// Gets or sets a concise outcome diagnostic.
    /// </summary>
    public string? Diagnostic { get; set; }
}
